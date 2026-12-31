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

/// <summary>表單資料的修改紀錄：誰、什麼時候、在哪個簽核關卡，把哪個欄位從什麼改成什麼。</summary>
[Table("dyn_change_log")]
public class DynChangeLog
{
    [Key, Column("log_id")] public long LogId { get; set; }
    [Column("tenant_id")] public long TenantId { get; set; }
    [Column("form_code"), MaxLength(30)] public string FormCode { get; set; } = "";
    [Column("row_id")] public long RowId { get; set; }
    /// <summary>create 建立、edit 一般修改、task 簽核關卡中修改、delete 刪除。</summary>
    [Column("source"), MaxLength(10)] public string Source { get; set; } = "edit";
    [Column("instance_id")] public long? InstanceId { get; set; }
    [Column("task_id")] public long? TaskId { get; set; }
    [Column("node_name"), MaxLength(100)] public string? NodeName { get; set; }
    [Column("user_id")] public long? UserId { get; set; }
    [Column("user_name"), MaxLength(64)] public string? UserName { get; set; }
    [Column("field"), MaxLength(80)] public string Field { get; set; } = "";
    [Column("field_label"), MaxLength(100)] public string? FieldLabel { get; set; }
    [Column("old_value"), MaxLength(2000)] public string? OldValue { get; set; }
    [Column("new_value"), MaxLength(2000)] public string? NewValue { get; set; }
    [Column("change_time")] public DateTime ChangeTime { get; set; }
}
