using System.Collections.Concurrent;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using MarkKe.Common.Abstractions;
using MarkKe.Common.Exceptions;
using MarkKe.Data;
using MarkKe.Framework.Extensions;

namespace MarkKe.Framework.Services;

/// <summary>
/// 租戶專屬資料庫的管理：啟動時載入各租戶的連線、建立新租戶的資料庫、版本升級時替每個租戶的資料庫補表補欄位，
/// 並提供「所有租戶」的清單給背景工作使用。
/// </summary>
public sealed class TenantDatabaseService
{
    private readonly TenantConnectionRouter _router;
    private readonly IServiceScopeFactory _scopes;
    private readonly IConfiguration _config;
    private readonly ILogger<TenantDatabaseService> _log;
    private readonly ConcurrentDictionary<long, string?> _status = new();

    public TenantDatabaseService(TenantConnectionRouter router, IServiceScopeFactory scopes, IConfiguration config, ILogger<TenantDatabaseService> log)
    { _router = router; _scopes = scopes; _config = config; _log = log; }

    /// <summary>可否設定租戶專屬資料庫（Tenant:Enabled 且 Tenant:DedicatedDatabase 為 true）。</summary>
    public bool DedicatedAllowed => _config.GetValue("Tenant:Enabled", false) && _config.GetValue("Tenant:DedicatedDatabase", false);

    /// <summary>連線字串範本（Tenant:DatabaseTemplate），<c>{code}</c> 會換成租戶代碼。沒設定時是 null。</summary>
    public string? Template => _config["Tenant:DatabaseTemplate"] is { Length: > 0 } t ? t : null;

    public IReadOnlyCollection<long> DedicatedIds => _router.DedicatedTenantIds;

    public string? Derive(string tenantCode)
        => Template is { } t && t.Contains("{code}") ? t.Replace("{code}", tenantCode.Replace('-', '_')) : null;

    /// <summary>最近一次升級／檢查的結果：沒有項目 = 尚未檢查；null = 正常；字串 = 錯誤訊息。</summary>
    public IReadOnlyDictionary<long, string?> Status => _status;

    public static string Mask(string? conn)
    {
        if (string.IsNullOrEmpty(conn)) return "";
        return System.Text.RegularExpressions.Regex.Replace(conn, @"(?i)(password|pwd)\s*=\s*[^;]*", "$1=******");
    }

    /// <summary>從主資料庫讀出有專屬資料庫的租戶，登錄到路由。啟動時（主資料庫建好之後）呼叫。</summary>
    public async Task LoadAsync(CancellationToken ct = default)
    {
        using var scope = _scopes.CreateScope();
        using var central = scope.ServiceProvider.GetRequiredService<CentralDb>().Create();
        var rows = await central.SysTenants.AsNoTracking().Where(t => t.DbConnection != null && t.DbConnection != "").Select(t => new { t.TenantId, t.DbConnection }).ToListAsync(ct);
        foreach (var r in rows) _router.Set(r.TenantId, r.DbConnection!);
    }

    /// <summary>所有租戶的編號（含預設租戶），背景工作逐一處理用。</summary>
    public async Task<List<long>> AllTenantIdsAsync(CancellationToken ct = default)
    {
        using var scope = _scopes.CreateScope();
        using var central = scope.ServiceProvider.GetRequiredService<CentralDb>().Create();
        return await central.SysTenants.AsNoTracking().Select(t => t.TenantId).ToListAsync(ct);
    }

    /// <summary>建立租戶的專屬資料庫（資料庫不存在會自動建立，需要有建立資料庫的權限），建好資料表與全域資料（選單、字典、參數）。</summary>
    public async Task ProvisionAsync(long tenantId, string connectionString, CancellationToken ct = default)
    {
        _router.Set(tenantId, connectionString);
        try { await InitializeAsync(tenantId, ct); _status[tenantId] = null; }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _router.Remove(tenantId); _status.TryRemove(tenantId, out _);
            throw new ServiceException("無法建立或連線到租戶的專屬資料庫：" + (ex.InnerException?.Message ?? ex.Message));
        }
    }

    /// <summary>替租戶專屬資料庫補上新版新增的資料表、欄位與選單（可重複執行）。</summary>
    public async Task UpgradeAsync(long tenantId, CancellationToken ct = default)
    {
        try { await InitializeAsync(tenantId, ct); _status[tenantId] = null; }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _status[tenantId] = ex.InnerException?.Message ?? ex.Message;
            throw;
        }
    }

    /// <summary>啟動時逐一升級所有有專屬資料庫的租戶；某個租戶失敗只記錄，不影響其他租戶與網站啟動。</summary>
    public async Task UpgradeAllAsync(CancellationToken ct = default)
    {
        foreach (var id in _router.DedicatedTenantIds)
        {
            try { await UpgradeAsync(id, ct); }
            catch (Exception ex) when (ex is not OperationCanceledException) { _log.LogError(ex, "租戶 {Tenant} 的專屬資料庫升級失敗，該租戶暫時無法使用", id); }
        }
    }

    private async Task InitializeAsync(long tenantId, CancellationToken ct)
    {
        await EnsureDatabaseExistsAsync(tenantId, ct);
        using (var scope = _scopes.CreateScope())
        {
            UseTenant(scope, tenantId);
            await DatabaseSeeder.InitializeTenantDatabaseAsync(scope.ServiceProvider.GetRequiredService<MarkKeDbContext>(), ct);
        }
        List<ExtensionInfo> exts;
        using (var s = _scopes.CreateScope()) exts = (s.ServiceProvider.GetService<IReadOnlyList<ExtensionInfo>>() ?? []).ToList();
        foreach (var ext in exts.Where(e => e.Instance is not null && e.Error is null))
        {
            using var scope = _scopes.CreateScope();
            UseTenant(scope, tenantId);
            await ext.Instance!.InitializeAsync(scope.ServiceProvider, ct);
        }
    }

    private static readonly System.Text.RegularExpressions.Regex SafeName = new("^[A-Za-z0-9_\\-]{1,64}$");

    /// <summary>資料庫不存在就建立（需要有建立資料庫的權限）。SQLite 是檔案，連線時自動建立，不需處理。</summary>
    private async Task EnsureDatabaseExistsAsync(long tenantId, CancellationToken ct)
    {
        using var scope = _scopes.CreateScope();
        UseTenant(scope, tenantId);
        var db = scope.ServiceProvider.GetRequiredService<MarkKeDbContext>();
        if (db.Database.IsSqlite()) return;
        var target = _router.ConnectionFor(tenantId);
        var b = new System.Data.Common.DbConnectionStringBuilder { ConnectionString = target };
        var key = new[] { "Database", "Initial Catalog" }.FirstOrDefault(k => b.ContainsKey(k)) ?? throw new InvalidOperationException("連線字串沒有指定資料庫名稱（Database=…）");
        var name = Convert.ToString(b[key]) ?? "";
        if (!SafeName.IsMatch(name)) throw new InvalidOperationException("資料庫名稱只能包含英文、數字、底線與連字號");
        b.Remove(key);

        var template = db.Database.GetDbConnection();
        await using var master = (System.Data.Common.DbConnection)Activator.CreateInstance(template.GetType())!;
        master.ConnectionString = b.ConnectionString;
        await master.OpenAsync(ct);
        await using var cmd = master.CreateCommand();
        if (db.Database.ProviderName?.Contains("mysql", StringComparison.OrdinalIgnoreCase) == true) cmd.CommandText = $"CREATE DATABASE IF NOT EXISTS `{name}` CHARACTER SET utf8mb4";
        else if (db.Database.IsSqlServer()) cmd.CommandText = $"IF DB_ID(N'{name}') IS NULL CREATE DATABASE [{name}]";
        else
        {
            cmd.CommandText = $"SELECT 1 FROM pg_database WHERE datname = '{name}'";
            if (await cmd.ExecuteScalarAsync(ct) is not null) return;
            cmd.CommandText = $"CREATE DATABASE \"{name}\"";
        }
        await cmd.ExecuteNonQueryAsync(ct);
    }

    private static void UseTenant(IServiceScope scope, long tenantId)
    {
        if (scope.ServiceProvider.GetRequiredService<ITenantContext>() is not TenantContext tc)
            throw new InvalidOperationException("目前使用自訂的 ITenantContext，內建的租戶專屬資料庫無法使用");
        tc.Use(tenantId);
    }
}
