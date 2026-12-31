using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace MarkKe.Notify;

/// <summary>通道類型。</summary>
public static class NotifyChannels
{
    public const string Email = "email";
    public const string Line = "line";
    public const string WeChat = "wechat";
    public const string InApp = "inapp";

    public static readonly string[] All = [Email, Line, WeChat, InApp];
    public static bool IsValid(string? c) => c is not null && All.Contains(c);

    public static string DisplayName(string c) => c switch
    {
        Email => "Email", Line => "LINE", WeChat => "微信公眾號", InApp => "站內信", _ => c
    };
}

public abstract class NotifyEntity
{
    [Column("tenant_id")] public long TenantId { get; set; }
    [Column("create_by"), MaxLength(64)] public string? CreateBy { get; set; }
    [Column("create_time")] public DateTime? CreateTime { get; set; }
    [Column("update_by"), MaxLength(64)] public string? UpdateBy { get; set; }
    [Column("update_time")] public DateTime? UpdateTime { get; set; }
}

/// <summary>每個租戶、每種通道一份設定（金鑰等放在 ConfigJson）。</summary>
[Table("notify_channel")]
public class NotifyChannel : NotifyEntity
{
    [Key, Column("channel_id")] public long ChannelId { get; set; }
    [Column("channel_type"), MaxLength(20)] public string ChannelType { get; set; } = "";
    [Column("enabled")] public bool Enabled { get; set; }
    [Column("config_json"), MaxLength(4000)] public string ConfigJson { get; set; } = "{}";
}

/// <summary>通知範本。標題與內容可用 <c>{{參數名}}</c> 插入參數。</summary>
[Table("notify_template")]
public class NotifyTemplate : NotifyEntity
{
    [Key, Column("template_id")] public long TemplateId { get; set; }
    [Column("template_code"), MaxLength(64)] public string TemplateCode { get; set; } = "";
    [Column("template_name"), MaxLength(100)] public string TemplateName { get; set; } = "";
    [Column("title_tpl"), MaxLength(200)] public string TitleTpl { get; set; } = "";
    [Column("content_tpl"), MaxLength(2000)] public string ContentTpl { get; set; } = "";
    /// <summary>點開通知後要前往的網址（可含參數）。</summary>
    [Column("link_tpl"), MaxLength(500)] public string? LinkTpl { get; set; }
    /// <summary>微信公眾號「模板訊息」的模板編號；留空則用客服訊息（純文字）。</summary>
    [Column("wechat_template_id"), MaxLength(100)] public string? WeChatTemplateId { get; set; }
    /// <summary>微信模板的欄位對應，JSON，例如 {"first":"{{title}}","keyword1":"{{applicant}}"}。</summary>
    [Column("wechat_fields_json"), MaxLength(2000)] public string? WeChatFieldsJson { get; set; }
    [Column("status"), MaxLength(1)] public string Status { get; set; } = "0";
    [Column("remark"), MaxLength(500)] public string? Remark { get; set; }
}

/// <summary>通知規則：某事件發生時，用哪個範本、經過哪些通道、通知誰。</summary>
[Table("notify_rule")]
public class NotifyRule : NotifyEntity
{
    [Key, Column("rule_id")] public long RuleId { get; set; }
    [Column("rule_name"), MaxLength(100)] public string RuleName { get; set; } = "";
    [Column("event_code"), MaxLength(100)] public string EventCode { get; set; } = "";
    [Column("template_code"), MaxLength(64)] public string TemplateCode { get; set; } = "";
    /// <summary>通道，逗號分隔：email,line,wechat,inapp。</summary>
    [Column("channels"), MaxLength(100)] public string Channels { get; set; } = "";
    /// <summary>收件對象 JSON：[{"type":"user","value":"3"},{"type":"role","value":"2"},{"type":"param","value":"applicantId"},{"type":"caller"}]</summary>
    [Column("recipients_json"), MaxLength(2000)] public string RecipientsJson { get; set; } = "[]";
    [Column("enabled")] public bool Enabled { get; set; } = true;
    [Column("remark"), MaxLength(500)] public string? Remark { get; set; }
}

/// <summary>發送紀錄（每位收件人、每個通道一筆）。</summary>
[Table("notify_log")]
public class NotifyLog
{
    [Key, Column("log_id")] public long LogId { get; set; }
    [Column("tenant_id")] public long TenantId { get; set; }
    [Column("channel_type"), MaxLength(20)] public string ChannelType { get; set; } = "";
    [Column("recipient"), MaxLength(200)] public string Recipient { get; set; } = "";
    [Column("user_id")] public long? UserId { get; set; }
    [Column("event_code"), MaxLength(100)] public string? EventCode { get; set; }
    [Column("template_code"), MaxLength(64)] public string? TemplateCode { get; set; }
    [Column("title"), MaxLength(200)] public string Title { get; set; } = "";
    [Column("content"), MaxLength(2000)] public string Content { get; set; } = "";
    /// <summary>success 成功、failed 失敗、skipped 略過（沒有收件地址、通道未啟用等）。</summary>
    [Column("status"), MaxLength(10)] public string Status { get; set; } = "";
    [Column("error"), MaxLength(500)] public string? Error { get; set; }
    [Column("create_time")] public DateTime? CreateTime { get; set; }
}

/// <summary>使用者與 LINE／微信帳號的綁定。</summary>
[Table("notify_binding")]
public class NotifyBinding
{
    [Key, Column("binding_id")] public long BindingId { get; set; }
    [Column("tenant_id")] public long TenantId { get; set; }
    [Column("user_id")] public long UserId { get; set; }
    [Column("channel_type"), MaxLength(20)] public string ChannelType { get; set; } = "";
    [Column("external_id"), MaxLength(100)] public string ExternalId { get; set; } = "";
    [Column("create_time")] public DateTime? CreateTime { get; set; }
}

/// <summary>站內信。</summary>
[Table("notify_inbox")]
public class NotifyInbox
{
    [Key, Column("msg_id")] public long MsgId { get; set; }
    [Column("tenant_id")] public long TenantId { get; set; }
    [Column("user_id")] public long UserId { get; set; }
    [Column("title"), MaxLength(200)] public string Title { get; set; } = "";
    [Column("content"), MaxLength(2000)] public string Content { get; set; } = "";
    [Column("link"), MaxLength(500)] public string? Link { get; set; }
    [Column("is_read")] public bool IsRead { get; set; }
    [Column("create_time")] public DateTime? CreateTime { get; set; }
}
