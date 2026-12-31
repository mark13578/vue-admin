using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace MarkKe.Workflow;

public abstract class WfEntity
{
    [Column("tenant_id")] public long TenantId { get; set; }
    [Column("create_time")] public DateTime? CreateTime { get; set; }
}

/// <summary>流程定義（每次修改發布會是新的版本；進行中的單據固定用發起時的版本）。</summary>
[Table("wf_definition")]
public class WfDefinition : WfEntity
{
    [Key, Column("definition_id")] public long DefinitionId { get; set; }
    [Column("code"), MaxLength(64)] public string Code { get; set; } = "";
    [Column("name"), MaxLength(100)] public string Name { get; set; } = "";
    [Column("version")] public int Version { get; set; } = 1;
    /// <summary>0 草稿、1 已發布（目前生效）、2 已被新版本取代。</summary>
    [Column("status"), MaxLength(1)] public string Status { get; set; } = "0";
    [Column("graph_json")] public string GraphJson { get; set; } = "{}";
    [Column("remark"), MaxLength(500)] public string? Remark { get; set; }
    [Column("publish_time")] public DateTime? PublishTime { get; set; }
    [Column("create_by"), MaxLength(64)] public string? CreateBy { get; set; }
    [Column("update_time")] public DateTime? UpdateTime { get; set; }
}

public static class WfInstanceStatus
{
    public const string Running = "running";
    /// <summary>找不到簽核人等需要管理員處理的狀況，流程暫停。</summary>
    public const string Paused = "paused";
    /// <summary>被退回給起單人，等起單人修改後重新送出。</summary>
    public const string Returned = "returned";
    public const string Approved = "approved";
    public const string Rejected = "rejected";
    public const string Withdrawn = "withdrawn";

    public static bool IsTerminal(string s) => s is Approved or Rejected or Withdrawn;
}

/// <summary>一張簽核單。</summary>
[Table("wf_instance")]
public class WfInstance : WfEntity
{
    [Key, Column("instance_id")] public long InstanceId { get; set; }
    [Column("definition_id")] public long DefinitionId { get; set; }
    [Column("definition_code"), MaxLength(64)] public string DefinitionCode { get; set; } = "";
    [Column("definition_name"), MaxLength(100)] public string DefinitionName { get; set; } = "";
    [Column("version")] public int Version { get; set; }
    [Column("title"), MaxLength(200)] public string Title { get; set; } = "";
    /// <summary>對應的業務單據（讓其他模組找回自己的資料）。</summary>
    [Column("business_key"), MaxLength(100)] public string? BusinessKey { get; set; }
    /// <summary>業務單號（給人看的單號，例如自訂表單的「單號」欄位）。空白時畫面顯示內碼 <see cref="InstanceId"/>。</summary>
    [Column("doc_no"), MaxLength(100)] public string? DocNo { get; set; }
    [Column("initiator_id")] public long InitiatorId { get; set; }
    [Column("initiator_dept_id")] public long? InitiatorDeptId { get; set; }
    /// <summary>表單資料（JSON 物件），條件分支與「表單欄位」簽核人會讀它。</summary>
    [Column("data_json")] public string DataJson { get; set; } = "{}";
    [Column("status"), MaxLength(12)] public string Status { get; set; } = WfInstanceStatus.Running;
    [Column("pause_reason"), MaxLength(300)] public string? PauseReason { get; set; }
    [Column("start_time")] public DateTime StartTime { get; set; }
    [Column("end_time")] public DateTime? EndTime { get; set; }
    /// <summary>子單：來自哪張主單、主單的哪一次節點紀錄（子流程節點）。主單為 null。</summary>
    [Column("parent_instance_id")] public long? ParentInstanceId { get; set; }
    [Column("parent_node_inst_id")] public long? ParentNodeInstId { get; set; }
}

/// <summary>流程走到某個簽核節點／匯合節點的一次紀錄（同一節點被退回再走會有多筆）。</summary>
[Table("wf_node_inst")]
public class WfNodeInst : WfEntity
{
    [Key, Column("node_inst_id")] public long NodeInstId { get; set; }
    [Column("instance_id")] public long InstanceId { get; set; }
    [Column("node_id"), MaxLength(64)] public string NodeId { get; set; } = "";
    [Column("node_type"), MaxLength(20)] public string NodeType { get; set; } = "";
    [Column("node_name"), MaxLength(100)] public string NodeName { get; set; } = "";
    /// <summary>active 進行中、done 完成、cancelled 被取消（退回、撤回、他支分流先結束等）、paused 找不到簽核人。</summary>
    [Column("status"), MaxLength(10)] public string Status { get; set; } = "active";
    /// <summary>這個節點之前的上一個簽核節點（「退回上一關」要回到它）。</summary>
    [Column("prev_node_inst_id")] public long? PrevNodeInstId { get; set; }
    /// <summary>並簽匯合：已到達的進線數。</summary>
    [Column("arrived")] public int Arrived { get; set; }
    [Column("finish_time")] public DateTime? FinishTime { get; set; }
}

public static class WfTaskKind
{
    public const string Normal = "normal";
    /// <summary>被加簽的人：先簽，簽完才輪到原簽核人。</summary>
    public const string AddSign = "addsign";
    /// <summary>起單人被退回後的「重新送出」待辦。</summary>
    public const string Resubmit = "resubmit";
}

/// <summary>待辦／已辦。</summary>
[Table("wf_task")]
public class WfTask : WfEntity
{
    [Key, Column("task_id")] public long TaskId { get; set; }
    [Column("instance_id")] public long InstanceId { get; set; }
    [Column("node_inst_id")] public long NodeInstId { get; set; }
    [Column("node_id"), MaxLength(64)] public string NodeId { get; set; } = "";
    [Column("node_name"), MaxLength(100)] public string NodeName { get; set; } = "";
    [Column("assignee_id")] public long AssigneeId { get; set; }
    [Column("kind"), MaxLength(10)] public string Kind { get; set; } = WfTaskKind.Normal;
    [Column("parent_task_id")] public long? ParentTaskId { get; set; }
    /// <summary>pending 待處理、waiting 等加簽的人先簽、approved 同意、returned 退回、rejected 否決、transferred 已轉交、cancelled 被取消、done（重新送出）。</summary>
    [Column("status"), MaxLength(12)] public string Status { get; set; } = "pending";
    [Column("action"), MaxLength(20)] public string? Action { get; set; }
    [Column("comment"), MaxLength(500)] public string? Comment { get; set; }
    [Column("due_time")] public DateTime? DueTime { get; set; }
    [Column("reminded")] public bool Reminded { get; set; }
    /// <summary>代理人代簽時，原本的簽核人（待辦屬於代理人，簽核紀錄標示「代 某某」）。</summary>
    [Column("original_assignee_id")] public long? OriginalAssigneeId { get; set; }
    [Column("finish_time")] public DateTime? FinishTime { get; set; }
}

/// <summary>簽核紀錄（誰在什麼時候做了什麼）。</summary>
[Table("wf_log")]
public class WfLog : WfEntity
{
    [Key, Column("log_id")] public long LogId { get; set; }
    [Column("instance_id")] public long InstanceId { get; set; }
    [Column("task_id")] public long? TaskId { get; set; }
    [Column("node_id"), MaxLength(64)] public string? NodeId { get; set; }
    [Column("node_name"), MaxLength(100)] public string? NodeName { get; set; }
    [Column("user_id")] public long? UserId { get; set; }
    [Column("action"), MaxLength(20)] public string Action { get; set; } = "";
    [Column("comment"), MaxLength(500)] public string? Comment { get; set; }
}

/// <summary>代理人設定：委託人在期間內，新產生的待辦直接交給代理人（不連鎖轉給代理人的代理人）。</summary>
[Table("wf_delegation")]
public class WfDelegation : WfEntity
{
    [Key, Column("delegation_id")] public long DelegationId { get; set; }
    /// <summary>委託人（原簽核人）。</summary>
    [Column("user_id")] public long UserId { get; set; }
    [Column("delegate_id")] public long DelegateId { get; set; }
    [Column("start_time")] public DateTime StartTime { get; set; }
    [Column("end_time")] public DateTime EndTime { get; set; }
    /// <summary>只代理這個流程；空白 = 全部流程。</summary>
    [Column("definition_code"), MaxLength(64)] public string? DefinitionCode { get; set; }
    [Column("enabled")] public bool Enabled { get; set; } = true;
    [Column("remark"), MaxLength(200)] public string? Remark { get; set; }
}

/// <summary>個人常用的簽核意見片語。</summary>
[Table("wf_phrase")]
public class WfPhrase : WfEntity
{
    [Key, Column("phrase_id")] public long PhraseId { get; set; }
    [Column("user_id")] public long UserId { get; set; }
    [Column("text"), MaxLength(200)] public string Text { get; set; } = "";
    [Column("sort_no")] public int SortNo { get; set; }
}

/// <summary>個人簽名／電子章圖片（PNG 或 JPEG，data URL，限 200 KB），列印簽核單時顯示。</summary>
[Table("wf_signature")]
public class WfSignature : WfEntity
{
    [Key, Column("signature_id")] public long SignatureId { get; set; }
    [Column("user_id")] public long UserId { get; set; }
    [Column("image_data")] public string ImageData { get; set; } = "";
}
