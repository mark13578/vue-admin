using System.Collections.Concurrent;
using System.Data.Common;
using System.Reflection;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace MarkKe.Data;

/// <summary>
/// 租戶資料庫路由：租戶若有專屬資料庫（sys_tenant.db_connection），該租戶的所有資料查詢就連到那個資料庫；
/// 沒有的租戶（含預設租戶）連到主資料庫。每個 DbContext 在「每次開啟連線」時才決定連到哪裡，
/// 所以先建立 DbContext、之後才設定租戶（登入流程就是這樣）也不會連錯。
/// 各 DbContext 只要有公開的 <c>long CurrentTenantId</c> 屬性（本專案所有 DbContext 的慣例）就會被路由。
/// </summary>
public sealed class TenantConnectionRouter : DbConnectionInterceptor
{
    private static readonly ConcurrentDictionary<Type, Func<object, long>?> Readers = new();
    private readonly ConcurrentDictionary<long, string> _dedicated = new();
    private readonly string _main;

    public TenantConnectionRouter(IConfiguration configuration) => _main = MainConnectionString(configuration);

    public static string MainConnectionString(IConfiguration configuration)
        => configuration.GetConnectionString("Default") ?? configuration["Database:ConnectionString"] ?? "Data Source=markke.db";

    public string Main => _main;

    private string? _mainDb;
    private string? MainDatabase => _mainDb ??= Parse(_main);
    private static string? Parse(string conn)
    {
        try
        {
            var b = new DbConnectionStringBuilder { ConnectionString = conn };
            var k = DbKeys.FirstOrDefault(x => b.ContainsKey(x));
            return k is null ? null : Convert.ToString(b[k]);
        }
        catch (ArgumentException) { return null; }
    }

    /// <summary>登錄（或更新）租戶的專屬資料庫。</summary>
    public void Set(long tenantId, string connectionString) => _dedicated[tenantId] = connectionString;
    public void Remove(long tenantId) => _dedicated.TryRemove(tenantId, out _);
    public bool IsDedicated(long tenantId) => _dedicated.ContainsKey(tenantId);
    public IReadOnlyCollection<long> DedicatedTenantIds => _dedicated.Keys.ToArray();
    public string ConnectionFor(long tenantId) => _dedicated.TryGetValue(tenantId, out var c) ? c : _main;

    private static long? TenantOf(DbContext? ctx)
    {
        if (ctx is null) return null;
        var reader = Readers.GetOrAdd(ctx.GetType(), static t =>
        {
            var p = t.GetProperty("CurrentTenantId", BindingFlags.Public | BindingFlags.Instance);
            return p is { PropertyType: var pt } && pt == typeof(long) && p.CanRead ? o => (long)p.GetValue(o)! : null;
        });
        return reader?.Invoke(ctx);
    }

    private static readonly string[] DbKeys = ["Database", "Initial Catalog"];

    private void Route(DbConnection connection, DbContext? context)
    {
        if (TenantOf(context) is not { } tenant || !_dedicated.TryGetValue(tenant, out var target)) return;   // 沒有專屬資料庫：維持原本的連線
        var current = connection.ConnectionString;
        if (string.Equals(current, target, StringComparison.Ordinal)) return;
        try
        {
            // EF 建立資料庫時會用「不含資料庫名稱」（SQL Server 是 master）的連線；這種連線沿用目標連線，但資料庫名稱照原本那條。
            // 一般連線的資料庫名稱就是主資料庫的名稱，直接換成目標連線。
            var cur = new DbConnectionStringBuilder { ConnectionString = current };
            var tgt = new DbConnectionStringBuilder { ConnectionString = target };
            var key = DbKeys.FirstOrDefault(k => tgt.ContainsKey(k));
            if (key is not null)
            {
                var curKey = DbKeys.FirstOrDefault(k => cur.ContainsKey(k));
                var curDb = curKey is null ? null : Convert.ToString(cur[curKey]);
                if (string.IsNullOrEmpty(curDb)) { tgt.Remove(key); target = tgt.ConnectionString; }
                else if (!string.Equals(curDb, MainDatabase, StringComparison.OrdinalIgnoreCase)) { tgt[key] = curDb; target = tgt.ConnectionString; }
            }
        }
        catch (ArgumentException) { }
        connection.ConnectionString = target;
    }

    public override InterceptionResult ConnectionOpening(DbConnection connection, ConnectionEventData eventData, InterceptionResult result)
    { Route(connection, eventData.Context); return result; }

    public override ValueTask<InterceptionResult> ConnectionOpeningAsync(DbConnection connection, ConnectionEventData eventData, InterceptionResult result, CancellationToken cancellationToken = default)
    { Route(connection, eventData.Context); return ValueTask.FromResult(result); }
}
