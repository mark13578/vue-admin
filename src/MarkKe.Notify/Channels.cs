using System.Net.Http.Json;
using System.Net.Mail;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Configuration;
using MarkKe.Common.Abstractions;

namespace MarkKe.Notify;

/// <summary>各通道的設定欄位，存在 <see cref="NotifyChannel.ConfigJson"/>。</summary>
public static class ChannelConfig
{
    /// <summary>各通道的欄位與是否為機密（機密欄位讀取時遮蔽）。</summary>
    public static readonly IReadOnlyDictionary<string, (string Key, bool Secret)[]> Fields = new Dictionary<string, (string, bool)[]>
    {
        [NotifyChannels.Email] = [("host", false), ("port", false), ("enableSsl", false), ("userName", false), ("password", true), ("fromAddress", false), ("fromName", false)],
        [NotifyChannels.Line] = [("channelAccessToken", true), ("channelSecret", true)],
        [NotifyChannels.WeChat] = [("appId", false), ("appSecret", true), ("token", true)],
        [NotifyChannels.InApp] = [],
    };

    public const string Mask = "******";

    public static JsonObject Parse(string? json)
    {
        try { return JsonNode.Parse(string.IsNullOrWhiteSpace(json) ? "{}" : json) as JsonObject ?? new JsonObject(); }
        catch (JsonException) { return new JsonObject(); }
    }

    public static string Get(JsonObject cfg, string key) => cfg[key]?.ToString() ?? "";
}

/// <summary>一個通道實作：把一則通知送到某個收件地址。</summary>
public interface INotifyChannel
{
    string Type { get; }
    /// <summary>通道需要的收件地址（Email 位址、LINE userId、微信 openid、站內信為使用者編號）。回傳 null 表示這位收件人在這個通道沒有地址。</summary>
    Task SendAsync(ChannelSendContext ctx, CancellationToken ct);
}

public sealed class ChannelSendContext
{
    public required JsonObject Config { get; init; }
    public required long TenantId { get; init; }
    public required string Address { get; init; }
    public long? UserId { get; init; }
    public required string Title { get; init; }
    public required string Content { get; init; }
    public string? Link { get; init; }
    public string? WeChatTemplateId { get; init; }
    public IReadOnlyDictionary<string, string>? WeChatFields { get; init; }
}

// ---------------------------------------------------------------- Email
public interface ISmtpSender
{
    Task SendAsync(JsonObject config, string to, string subject, string body, CancellationToken ct);
}

/// <summary>預設使用 .NET 內建的 SmtpClient。測試時可換成假的實作。</summary>
public class SmtpClientSender : ISmtpSender
{
    public async Task SendAsync(JsonObject config, string to, string subject, string body, CancellationToken ct)
    {
        var host = ChannelConfig.Get(config, "host");
        if (host == "") throw new InvalidOperationException("尚未設定 SMTP 伺服器");
        var port = int.TryParse(ChannelConfig.Get(config, "port"), out var p) ? p : 25;
        var from = ChannelConfig.Get(config, "fromAddress");
        if (from == "") from = ChannelConfig.Get(config, "userName");
        if (from == "") throw new InvalidOperationException("尚未設定寄件者信箱");

        using var client = new SmtpClient(host, port) { EnableSsl = bool.TryParse(ChannelConfig.Get(config, "enableSsl"), out var ssl) && ssl, Timeout = 15000 };
        var user = ChannelConfig.Get(config, "userName");
        if (user != "") client.Credentials = new System.Net.NetworkCredential(user, ChannelConfig.Get(config, "password"));
        using var mail = new MailMessage { From = new MailAddress(from, ChannelConfig.Get(config, "fromName")), Subject = subject, Body = body, IsBodyHtml = false, SubjectEncoding = Encoding.UTF8, BodyEncoding = Encoding.UTF8 };
        mail.To.Add(to);
        await client.SendMailAsync(mail, ct);
    }
}

public class EmailChannel : INotifyChannel
{
    private readonly ISmtpSender _smtp;
    public EmailChannel(ISmtpSender smtp) => _smtp = smtp;
    public string Type => NotifyChannels.Email;

    public Task SendAsync(ChannelSendContext c, CancellationToken ct)
        => _smtp.SendAsync(c.Config, c.Address, c.Title, string.IsNullOrEmpty(c.Link) ? c.Content : c.Content + "\n\n" + c.Link, ct);
}

// ---------------------------------------------------------------- LINE
public class LineChannel : INotifyChannel
{
    private readonly IHttpClientFactory _http;
    private readonly string _apiBase;

    public LineChannel(IHttpClientFactory http, IConfiguration configuration)
    {
        _http = http;
        _apiBase = (configuration["Notify:LineApiBase"] ?? "https://api.line.me").TrimEnd('/');
    }

    public string Type => NotifyChannels.Line;

    public async Task SendAsync(ChannelSendContext c, CancellationToken ct)
    {
        var token = ChannelConfig.Get(c.Config, "channelAccessToken");
        if (token == "") throw new InvalidOperationException("尚未設定 LINE Channel access token");
        await PushAsync(_http, _apiBase, token, c.Address, FormatText(c.Title, c.Content, c.Link), ct);
    }

    public static string FormatText(string title, string content, string? link)
    {
        var sb = new StringBuilder();
        if (!string.IsNullOrWhiteSpace(title)) sb.Append(title).Append('\n');
        sb.Append(content);
        if (!string.IsNullOrWhiteSpace(link)) sb.Append('\n').Append(link);
        var text = sb.ToString();
        return text.Length > 5000 ? text[..5000] : text;          // LINE 單則文字上限 5000 字
    }

    public static async Task PushAsync(IHttpClientFactory http, string apiBase, string token, string to, string text, CancellationToken ct)
    {
        var client = http.CreateClient(NotifyHttp.ClientName);
        using var req = new HttpRequestMessage(HttpMethod.Post, apiBase + "/v2/bot/message/push")
        {
            Content = JsonContent.Create(new { to, messages = new[] { new { type = "text", text } } })
        };
        req.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
        using var resp = await client.SendAsync(req, ct);
        if (!resp.IsSuccessStatusCode)
            throw new InvalidOperationException($"LINE 回應 {(int)resp.StatusCode}：{Trim(await resp.Content.ReadAsStringAsync(ct))}");
    }

    internal static string Trim(string s) => s.Length > 300 ? s[..300] : s;
}

// ---------------------------------------------------------------- 微信公眾號
public class WeChatChannel : INotifyChannel
{
    private readonly IHttpClientFactory _http;
    private readonly ICacheService _cache;
    private readonly string _apiBase;

    public WeChatChannel(IHttpClientFactory http, ICacheService cache, IConfiguration configuration)
    {
        _http = http;
        _cache = cache;
        _apiBase = (configuration["Notify:WeChatApiBase"] ?? "https://api.weixin.qq.com").TrimEnd('/');
    }

    public string Type => NotifyChannels.WeChat;

    private static string TokenKey(long tenantId) => "notify:wechat:token:" + tenantId;

    public async Task SendAsync(ChannelSendContext c, CancellationToken ct)
    {
        // access_token 失效（40001、42001）時重新取得再試一次
        for (var attempt = 0; ; attempt++)
        {
            var token = await GetAccessTokenAsync(c.TenantId, c.Config, attempt > 0, ct);
            var (code, msg) = await SendOnceAsync(token, c, ct);
            if (code == 0) return;
            if (attempt == 0 && code is 40001 or 42001 or 40014) continue;
            throw new InvalidOperationException($"微信回應 {code}：{msg}");
        }
    }

    private async Task<(int Code, string Msg)> SendOnceAsync(string token, ChannelSendContext c, CancellationToken ct)
    {
        var client = _http.CreateClient(NotifyHttp.ClientName);
        object body;
        string path;
        if (!string.IsNullOrEmpty(c.WeChatTemplateId))
        {
            var data = new Dictionary<string, object>();
            foreach (var kv in c.WeChatFields ?? new Dictionary<string, string>()) data[kv.Key] = new { value = kv.Value };
            if (data.Count == 0) { data["first"] = new { value = c.Title }; data["remark"] = new { value = c.Content }; }
            body = new { touser = c.Address, template_id = c.WeChatTemplateId, url = c.Link, data };
            path = "/cgi-bin/message/template/send";
        }
        else
        {
            // 客服訊息：只有使用者在 48 小時內與公眾號互動過才能發送
            body = new { touser = c.Address, msgtype = "text", text = new { content = LineChannel.FormatText(c.Title, c.Content, c.Link) } };
            path = "/cgi-bin/message/custom/send";
        }
        using var resp = await client.PostAsJsonAsync($"{_apiBase}{path}?access_token={Uri.EscapeDataString(token)}", body, ct);
        var json = JsonNode.Parse(await resp.Content.ReadAsStringAsync(ct)) as JsonObject;
        return (json?["errcode"]?.GetValue<int>() ?? (resp.IsSuccessStatusCode ? 0 : (int)resp.StatusCode), json?["errmsg"]?.ToString() ?? "");
    }

    public async Task<string> GetAccessTokenAsync(long tenantId, JsonObject config, bool forceRefresh, CancellationToken ct)
    {
        if (!forceRefresh)
        {
            var cached = await _cache.GetAsync<string>(TokenKey(tenantId), ct);
            if (!string.IsNullOrEmpty(cached)) return cached;
        }
        var appId = ChannelConfig.Get(config, "appId");
        var secret = ChannelConfig.Get(config, "appSecret");
        if (appId == "" || secret == "") throw new InvalidOperationException("尚未設定微信公眾號的 AppID 與 AppSecret");

        var client = _http.CreateClient(NotifyHttp.ClientName);
        var json = await client.GetFromJsonAsync<JsonObject>($"{_apiBase}/cgi-bin/token?grant_type=client_credential&appid={Uri.EscapeDataString(appId)}&secret={Uri.EscapeDataString(secret)}", ct);
        var token = json?["access_token"]?.ToString();
        if (string.IsNullOrEmpty(token)) throw new InvalidOperationException($"取得微信 access_token 失敗：{json?["errcode"]} {json?["errmsg"]}");
        var expires = json?["expires_in"]?.GetValue<int>() ?? 7200;
        await _cache.SetAsync(TokenKey(tenantId), token, TimeSpan.FromSeconds(Math.Max(60, expires - 300)), ct);   // 提早 5 分鐘更新
        return token;
    }
}

// ---------------------------------------------------------------- 站內信
public class InAppChannel : INotifyChannel
{
    private readonly NotifyDbContext _db;
    public InAppChannel(NotifyDbContext db) => _db = db;
    public string Type => NotifyChannels.InApp;

    public async Task SendAsync(ChannelSendContext c, CancellationToken ct)
    {
        _db.Inbox.Add(new NotifyInbox { UserId = long.Parse(c.Address), Title = c.Title, Content = c.Content, Link = c.Link });
        await _db.SaveChangesAsync(ct);
    }
}

public static class NotifyHttp
{
    public const string ClientName = "markke-notify";
}
