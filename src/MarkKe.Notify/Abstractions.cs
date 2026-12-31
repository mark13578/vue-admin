using System.Text.RegularExpressions;

namespace MarkKe.Notify;

/// <summary>收件人：可以是系統使用者（依通道自動找 Email／LINE／微信綁定／站內信），也可以直接給 Email。</summary>
public sealed record NotifyRecipient(long? UserId = null, string? Email = null, string? Label = null)
{
    public static NotifyRecipient User(long userId) => new(UserId: userId);
    public static NotifyRecipient Mail(string email) => new(Email: email);
}

/// <summary>要發送的通知。<see cref="Channels"/> 留空表示「所有已啟用的通道」。</summary>
public sealed class NotifyRequest
{
    public IReadOnlyList<NotifyRecipient> Recipients { get; set; } = [];
    public IReadOnlyList<string>? Channels { get; set; }
    public string Title { get; set; } = "";
    public string Content { get; set; } = "";
    public string? Link { get; set; }
    public string? EventCode { get; set; }
    public string? TemplateCode { get; set; }
    /// <summary>微信公眾號模板訊息用：模板編號與已套入參數的欄位值。</summary>
    public string? WeChatTemplateId { get; set; }
    public IReadOnlyDictionary<string, string>? WeChatFields { get; set; }
    /// <summary>通道尚未啟用也照常發送（設定頁的「發送測試」用）。</summary>
    public bool IgnoreEnabled { get; set; }
}

public sealed record NotifyDelivery(string Channel, string Recipient, string Status, string? Error);

public sealed class NotifyResult
{
    public List<NotifyDelivery> Deliveries { get; } = new();
    public int Success => Deliveries.Count(d => d.Status == "success");
    public int Failed => Deliveries.Count(d => d.Status == "failed");
    public int Skipped => Deliveries.Count(d => d.Status == "skipped");
}

/// <summary>
/// 通知引擎。開發人員在程式裡注入 <see cref="INotifier"/> 使用：
/// <c>PublishAsync</c> 觸發事件，由管理者在「通知規則」設定誰、用什麼通道、什麼範本收到；
/// <c>SendTemplateAsync</c> 直接用範本發送；<c>SendAsync</c> 完全自訂內容。
/// </summary>
public interface INotifier
{
    /// <summary>直接發送（不經過範本與規則）。</summary>
    Task<NotifyResult> SendAsync(NotifyRequest request, CancellationToken ct = default);

    /// <summary>用範本發送。<paramref name="channels"/> 留空 = 所有已啟用的通道。</summary>
    Task<NotifyResult> SendTemplateAsync(string templateCode, IEnumerable<NotifyRecipient> recipients,
        IReadOnlyDictionary<string, string>? parameters = null, IEnumerable<string>? channels = null, CancellationToken ct = default);

    /// <summary>
    /// 觸發事件：找出啟用中的「通知規則」，依規則的範本、通道與收件對象發送。
    /// <paramref name="callerRecipients"/> 供規則中「呼叫端指定」的收件對象使用；參數名稱同時用於範本與規則的「參數指定使用者」。
    /// 沒有任何規則時什麼都不做。
    /// </summary>
    Task<NotifyResult> PublishAsync(string eventCode, IReadOnlyDictionary<string, string>? parameters = null,
        IEnumerable<NotifyRecipient>? callerRecipients = null, CancellationToken ct = default);
}

/// <summary>可在「通知規則」選擇的事件。核心與擴充模組各自註冊（<c>services.AddNotifyEvent(...)</c>）。</summary>
public sealed record NotifyEventDefinition(string Code, string Name, IReadOnlyList<string> Parameters);

public sealed class NotifyEventCatalog
{
    private readonly List<NotifyEventDefinition> _events;
    public NotifyEventCatalog(IEnumerable<NotifyEventDefinition> events) => _events = events.GroupBy(e => e.Code).Select(g => g.Last()).OrderBy(e => e.Code).ToList();
    public IReadOnlyList<NotifyEventDefinition> All => _events;
}

/// <summary>範本變數替換：<c>{{名稱}}</c> 換成參數值，找不到的參數換成空字串。</summary>
public static partial class TemplateRenderer
{
    [GeneratedRegex(@"\{\{\s*([\w\.\-]+)\s*\}\}")]
    private static partial Regex Placeholder();

    public static string Render(string? template, IReadOnlyDictionary<string, string>? parameters)
    {
        if (string.IsNullOrEmpty(template)) return "";
        return Placeholder().Replace(template, m => parameters is not null && parameters.TryGetValue(m.Groups[1].Value, out var v) ? v : "");
    }

    /// <summary>範本裡用到的參數名稱。</summary>
    public static IReadOnlyList<string> Names(string? template)
        => string.IsNullOrEmpty(template) ? [] : Placeholder().Matches(template).Select(m => m.Groups[1].Value).Distinct().ToList();
}
