using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace MarkKe.Data.Entities;

/// <summary>資料列屬於某個租戶；查詢自動過濾、寫入自動填入。</summary>
public interface ITenantEntity
{
    long TenantId { get; set; }
}

/// <summary>租戶本身（全域資料表，不受租戶過濾）。</summary>
[Table("sys_tenant")]
public class SysTenant : BaseEntity
{
    [Key]
    [Column("tenant_id")]
    public long TenantId { get; set; }

    /// <summary>登入時輸入的租戶代碼，全域唯一，不分大小寫。</summary>
    [Column("tenant_code")]
    [MaxLength(32)]
    public string TenantCode { get; set; } = string.Empty;

    [Column("tenant_name")]
    [MaxLength(100)]
    public string TenantName { get; set; } = string.Empty;

    /// <summary>0 正常、1 停用</summary>
    [Column("status")]
    [MaxLength(1)]
    public string Status { get; set; } = "0";

    /// <summary>到期時間（UTC），空值代表永不過期</summary>
    [Column("expire_time")]
    public DateTime? ExpireTime { get; set; }

    /// <summary>專屬資料庫的連線字串；空值代表使用主資料庫（以 tenant_id 區隔資料）。含密碼，API 回傳時要遮蔽。</summary>
    [Column("db_connection")]
    [MaxLength(1000)]
    public string? DbConnection { get; set; }
}
