using MarkKe.Data.Entities;

namespace MarkKe.Framework.Security;

public class LoginUser
{
    public long UserId { get; set; }
    public long TenantId { get; set; } = MarkKe.Common.Abstractions.TenantConstants.DefaultTenantId;
    /// <summary>平台超級管理員目前「進入」的租戶；空值代表在自己的租戶。</summary>
    public long? ActingTenantId { get; set; }
    public long? DeptId { get; set; }
    public string Token { get; set; } = string.Empty;
    public long LoginTime { get; set; }
    public long ExpireTime { get; set; }
    public string Ipaddr { get; set; } = string.Empty;
    public string LoginLocation { get; set; } = string.Empty;
    public string Browser { get; set; } = string.Empty;
    public string Os { get; set; } = string.Empty;
    /// <summary>登入原則要求先改密碼（初始密碼或已過期）：改完之前只能呼叫改密碼相關的 API。</summary>
    public bool PwdChangeRequired { get; set; }
    public HashSet<string> Permissions { get; set; } = new();
    public SysUser User { get; set; } = new();
}
