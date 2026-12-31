using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace MarkKe.Data.Entities;

/// <summary>
/// 租戶的登入原則（每個租戶一筆；沒有資料列代表使用內建預設值）。
/// 設定內容以 JSON 存放：之後新增設定項目不需要改資料表，缺少的欄位自動用預設值。
/// 內容的定義與驗證在 MarkKe.Framework 的 LoginPolicy。
/// </summary>
[Table("sys_login_policy")]
public class SysLoginPolicy : BaseEntity, ITenantEntity
{
    [Key]
    [Column("policy_id")]
    public long PolicyId { get; set; }

    [Column("tenant_id")]
    public long TenantId { get; set; }

    [Column("policy_json")]
    [MaxLength(4000)]
    public string PolicyJson { get; set; } = "{}";
}
