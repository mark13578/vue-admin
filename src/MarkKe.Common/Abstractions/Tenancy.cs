namespace MarkKe.Common.Abstractions;

/// <summary>多租戶的固定值。單租戶部署時所有資料都屬於預設租戶。</summary>
public static class TenantConstants
{
    public const long DefaultTenantId = 1;
    public const string DefaultTenantCode = "default";
}

/// <summary>目前請求所屬的租戶。資料庫查詢會依此自動過濾。</summary>
public interface ITenantContext
{
    long TenantId { get; }
}

/// <summary>
/// 預設實作：每個請求（DI scope）一份，未指定時為預設租戶。
/// 登入前由登入流程依租戶代碼設定，登入後由 JWT 中介層依 token 內的租戶設定。
/// 延伸專案要改由其他來源決定租戶（如授權系統的 claim），可自行實作 <see cref="ITenantContext"/> 取代。
/// </summary>
public sealed class TenantContext : ITenantContext
{
    public long TenantId { get; private set; } = TenantConstants.DefaultTenantId;

    public void Use(long tenantId)
    {
        if (tenantId <= 0) throw new ArgumentOutOfRangeException(nameof(tenantId), "租戶編號必須大於 0");
        TenantId = tenantId;
    }
}

/// <summary>租戶的基本資訊，由 <see cref="ITenantProvider"/> 提供。</summary>
public sealed record TenantInfo(long TenantId, string TenantCode, string TenantName, bool Enabled, DateTime? ExpireTime)
{
    /// <summary>已啟用且未過期（到期時間為 UTC，空值代表永不過期）。</summary>
    public bool IsUsable(DateTime utcNow) => Enabled && (ExpireTime is null || ExpireTime.Value > utcNow);
}

/// <summary>
/// 租戶資訊來源（預設讀取本系統的 sys_tenant 資料表）。
/// 與授權系統整合時，實作此介面並註冊取代預設實作，即可由授權系統決定租戶是否存在、停用或到期。
/// </summary>
public interface ITenantProvider
{
    Task<TenantInfo?> FindByCodeAsync(string tenantCode, CancellationToken ct = default);
    Task<TenantInfo?> FindByIdAsync(long tenantId, CancellationToken ct = default);
}
