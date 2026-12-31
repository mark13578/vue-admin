using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace MarkKe.Dynamic;

/// <summary>表單設計。草稿與已發布各存一份：編輯只動草稿，發布才建立／補齊資料表並生效。</summary>
[Table("dyn_form")]
public class DynForm
{
    [Key, Column("form_id")] public long FormId { get; set; }
    [Column("tenant_id")] public long TenantId { get; set; }
    [Column("code"), MaxLength(30)] public string Code { get; set; } = "";
    [Column("name"), MaxLength(100)] public string Name { get; set; } = "";
    [Column("kind"), MaxLength(10)] public string Kind { get; set; } = "single";
    [Column("parent_code"), MaxLength(30)] public string? ParentCode { get; set; }
    /// <summary>0 草稿（尚未發布）、1 已發布。</summary>
    [Column("status"), MaxLength(1)] public string Status { get; set; } = "0";
    [Column("draft_json")] public string DraftJson { get; set; } = "{}";
    [Column("published_json")] public string? PublishedJson { get; set; }
    [Column("table_name"), MaxLength(80)] public string TableName { get; set; } = "";
    [Column("publish_time")] public DateTime? PublishTime { get; set; }
    [Column("create_by"), MaxLength(64)] public string? CreateBy { get; set; }
    [Column("create_time")] public DateTime? CreateTime { get; set; }
    [Column("update_time")] public DateTime? UpdateTime { get; set; }
}
