using Microsoft.EntityFrameworkCore;
using MarkKe.Common.Abstractions;
using MarkKe.Data;

namespace MarkKe.Framework.Services;

/// <summary>預設的租戶來源：讀取本系統的 sys_tenant。延伸專案可實作 <see cref="ITenantProvider"/> 取代（例如改問授權系統）。</summary>
public class DbTenantProvider : ITenantProvider
{
    // 每個請求都會查一次租戶是否仍可用，快取一小段時間避免每次都打資料庫；
    // 代價是停用／到期的租戶，最長要等這段時間才會讓既有的登入失效。
    private static readonly TimeSpan CacheTtl = TimeSpan.FromMinutes(1);

    // 租戶資料一律從主資料庫讀（租戶有專屬資料庫時，一般的 MarkKeDbContext 會連到那邊，那裡沒有租戶清單）
    private readonly CentralDb _central;
    private readonly ICacheService _cache;

    public DbTenantProvider(CentralDb central, ICacheService cache)
    {
        _central = central;
        _cache = cache;
    }

    /// <summary>租戶資訊的快取鍵。修改或停用租戶後要移除它，變更才會立即生效。</summary>
    public static string CacheKey(long tenantId) => "tenant_info:" + tenantId;

    /// <summary>租戶代碼一律以小寫比對與儲存。</summary>
    public static string NormalizeCode(string code) => code.Trim().ToLowerInvariant();

    public async Task<TenantInfo?> FindByCodeAsync(string tenantCode, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(tenantCode)) return null;
        var code = NormalizeCode(tenantCode);
        using var db = _central.Create();
        var row = await db.SysTenants.AsNoTracking().FirstOrDefaultAsync(t => t.TenantCode == code, ct);
        return row is null ? null : ToInfo(row);
    }

    public async Task<TenantInfo?> FindByIdAsync(long tenantId, CancellationToken ct = default)
    {
        var key = CacheKey(tenantId);
        var cached = await _cache.GetAsync<TenantInfo>(key);
        if (cached is not null) return cached;

        using var db = _central.Create();
        var row = await db.SysTenants.AsNoTracking().FirstOrDefaultAsync(t => t.TenantId == tenantId, ct);
        if (row is null) return null;
        var info = ToInfo(row);
        await _cache.SetAsync(key, info, CacheTtl);
        return info;
    }

    private static TenantInfo ToInfo(Data.Entities.SysTenant t)
        => new(t.TenantId, t.TenantCode, t.TenantName, t.Status == "0", t.ExpireTime);
}
