namespace MarkKe.Common.Abstractions;

/// <summary>
/// 哪些選單／權限只有平台（預設租戶）能用。
/// 選單、字典、系統參數、排程、監控與程式碼產生器是所有租戶共用的全域資料，
/// 讓租戶管理員使用會影響其他租戶（甚至看到其他租戶的快取內容），所以其他租戶一律拿不到這些權限。
/// 伺服器端在計算權限與選單時強制套用，即使有人直接呼叫 API 替角色加上這些選單也沒有效果。
/// </summary>
public static class TenantMenuPolicy
{
    private static readonly string[] PlatformPermPrefixes =
    [
        "system:tenant:", "system:menu:", "system:dict:", "system:config:",
        "monitor:job:", "monitor:server:", "monitor:cache:", "monitor:health:", "tool:"
    ];

    /// <summary>「系統工具」目錄本身沒有權限字串，用編號判斷（其下的選單都以 tool: 開頭）。</summary>
    private static readonly long[] PlatformMenuIds = [3];

    /// <summary>權限字串（可用逗號串多個）是否含平台層級權限。</summary>
    public static bool IsPlatformOnlyPerm(string? perms)
        => !string.IsNullOrWhiteSpace(perms)
           && perms.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                   .Any(p => PlatformPermPrefixes.Any(prefix => p.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)));

    public static bool IsPlatformOnly(long menuId, string? perms)
        => PlatformMenuIds.Contains(menuId) || IsPlatformOnlyPerm(perms);

    /// <summary>目前租戶是否只能使用租戶層級的選單（預設租戶就是平台，不受限制）。</summary>
    public static bool IsRestricted(long tenantId) => tenantId != TenantConstants.DefaultTenantId;
}
