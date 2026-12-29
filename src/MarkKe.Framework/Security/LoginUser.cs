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
    public HashSet<string> Permissions { get; set; } = new();
    public SysUser User { get; set; } = new();
}
