using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Xml.Linq;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MarkKe.Common.Abstractions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace MarkKe.Notify.Controllers;

/// <summary>
/// LINE 與微信公眾號的回呼網址（免登入，靠簽章驗證）。每個租戶用自己的網址與金鑰：
/// <c>/notify/webhook/line/{租戶代碼}</c>、<c>/notify/webhook/wechat/{租戶代碼}</c>。
/// 使用者把「綁定碼」傳給官方帳號，就會把該 LINE／微信帳號綁到系統使用者。
/// </summary>
[AllowAnonymous]
[ApiController]
[Route("notify/webhook")]
public class NotifyWebhookController : ControllerBase
{
    private readonly NotifyDbContext _db;
    private readonly BindingService _bindings;
    private readonly ITenantProvider _tenants;
    private readonly ITenantContext _tenantContext;
    private readonly IHttpClientFactory _http;
    private readonly string _lineApiBase;

    public NotifyWebhookController(NotifyDbContext db, BindingService bindings, ITenantProvider tenants, ITenantContext tenantContext,
        IHttpClientFactory http, IConfiguration configuration)
    {
        _db = db; _bindings = bindings; _tenants = tenants; _tenantContext = tenantContext; _http = http;
        _lineApiBase = (configuration["Notify:LineApiBase"] ?? "https://api.line.me").TrimEnd('/');
    }

    private async Task<bool> UseTenantAsync(string tenantCode)
    {
        var t = await _tenants.FindByCodeAsync(tenantCode);
        if (t is null || !t.IsUsable(DateTime.UtcNow) || _tenantContext is not TenantContext tc) return false;
        tc.Use(t.TenantId);
        return true;
    }

    private async Task<JsonObject?> ConfigAsync(string type)
    {
        var row = await _db.Channels.AsNoTracking().FirstOrDefaultAsync(c => c.ChannelType == type && c.Enabled);
        return row is null ? null : ChannelConfig.Parse(row.ConfigJson);
    }

    // ------------------------------------------------------------ LINE
    [HttpPost("line/{tenantCode}")]
    public async Task<IActionResult> Line(string tenantCode)
    {
        using var ms = new MemoryStream();
        await Request.Body.CopyToAsync(ms);
        var body = ms.ToArray();

        if (!await UseTenantAsync(tenantCode)) return NotFound();
        var cfg = await ConfigAsync(NotifyChannels.Line);
        var secret = cfg is null ? "" : ChannelConfig.Get(cfg, "channelSecret");
        if (secret == "") return NotFound();
        if (!VerifyLineSignature(secret, body, Request.Headers["X-Line-Signature"].ToString())) return Unauthorized();

        var events = (JsonNode.Parse(body) as JsonObject)?["events"] as JsonArray ?? [];
        foreach (var ev in events)
        {
            if (ev?["type"]?.ToString() != "message" || ev["message"]?["type"]?.ToString() != "text") continue;
            var userId = ev["source"]?["userId"]?.ToString();
            var text = ev["message"]?["text"]?.ToString() ?? "";
            var replyToken = ev["replyToken"]?.ToString();
            if (string.IsNullOrEmpty(userId)) continue;

            var bound = await _bindings.TryBindAsync(NotifyChannels.Line, text, userId);
            if (bound is not null && !string.IsNullOrEmpty(replyToken))
                await ReplyLineAsync(ChannelConfig.Get(cfg!, "channelAccessToken"), replyToken, "綁定成功，之後系統通知會傳到這裡。");
            else if (!string.IsNullOrEmpty(replyToken) && text.Trim().Length == 6 && text.Trim().All(char.IsAsciiDigit))
                await ReplyLineAsync(ChannelConfig.Get(cfg!, "channelAccessToken"), replyToken, "綁定碼不正確或已過期，請回系統重新產生。");
        }
        return Ok();
    }

    public static bool VerifyLineSignature(string channelSecret, byte[] body, string signature)
    {
        if (string.IsNullOrEmpty(signature)) return false;
        var expected = Convert.ToBase64String(HMACSHA256.HashData(Encoding.UTF8.GetBytes(channelSecret), body));
        return CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(expected), Encoding.UTF8.GetBytes(signature));
    }

    private async Task ReplyLineAsync(string token, string replyToken, string text)
    {
        if (token == "") return;
        try
        {
            var client = _http.CreateClient(NotifyHttp.ClientName);
            using var req = new HttpRequestMessage(HttpMethod.Post, _lineApiBase + "/v2/bot/message/reply")
            {
                Content = System.Net.Http.Json.JsonContent.Create(new { replyToken, messages = new[] { new { type = "text", text } } })
            };
            req.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
            using var _ = await client.SendAsync(req);
        }
        catch (HttpRequestException) { /* 回覆失敗不影響綁定結果 */ }
    }

    // ------------------------------------------------------------ 微信公眾號
    /// <summary>伺服器設定驗證：把 echostr 原樣回傳。</summary>
    [HttpGet("wechat/{tenantCode}")]
    public async Task<IActionResult> WeChatVerify(string tenantCode, string? signature, string? timestamp, string? nonce, string? echostr)
    {
        if (!await UseTenantAsync(tenantCode)) return NotFound();
        var cfg = await ConfigAsync(NotifyChannels.WeChat);
        var token = cfg is null ? "" : ChannelConfig.Get(cfg, "token");
        if (token == "" || !VerifyWeChatSignature(token, timestamp, nonce, signature)) return Unauthorized();
        return Content(echostr ?? "", "text/plain");
    }

    [HttpPost("wechat/{tenantCode}")]
    public async Task<IActionResult> WeChat(string tenantCode, string? signature, string? timestamp, string? nonce)
    {
        if (!await UseTenantAsync(tenantCode)) return NotFound();
        var cfg = await ConfigAsync(NotifyChannels.WeChat);
        var token = cfg is null ? "" : ChannelConfig.Get(cfg, "token");
        if (token == "" || !VerifyWeChatSignature(token, timestamp, nonce, signature)) return Unauthorized();

        string xml;
        using (var reader = new StreamReader(Request.Body, Encoding.UTF8)) xml = await reader.ReadToEndAsync();
        XElement root;
        try
        {
            var settings = new System.Xml.XmlReaderSettings { DtdProcessing = System.Xml.DtdProcessing.Prohibit, XmlResolver = null };
            using var xr = System.Xml.XmlReader.Create(new StringReader(xml), settings);
            root = XDocument.Load(xr).Root ?? throw new FormatException();
        }
        catch (Exception ex) when (ex is System.Xml.XmlException or FormatException) { return BadRequest(); }

        var from = root.Element("FromUserName")?.Value;      // 使用者的 openid
        var me = root.Element("ToUserName")?.Value;
        if (string.IsNullOrEmpty(from) || string.IsNullOrEmpty(me)) return Content("success", "text/plain");

        string? reply = null;
        var msgType = root.Element("MsgType")?.Value;
        if (msgType == "text")
        {
            var text = root.Element("Content")?.Value ?? "";
            if (await _bindings.TryBindAsync(NotifyChannels.WeChat, text, from) is not null) reply = "綁定成功，之後系統通知會傳到這裡。";
            else if (text.Trim().Length == 6 && text.Trim().All(char.IsAsciiDigit)) reply = "綁定碼不正確或已過期，請回系統重新產生。";
        }
        else if (msgType == "event" && root.Element("Event")?.Value == "subscribe")
            reply = "歡迎關注。要接收系統通知，請到系統的「個人中心」產生綁定碼，並把 6 位數字傳給我。";

        if (reply is null) return Content("success", "text/plain");
        var res = new XElement("xml",
            new XElement("ToUserName", new XCData(from)), new XElement("FromUserName", new XCData(me)),
            new XElement("CreateTime", DateTimeOffset.UtcNow.ToUnixTimeSeconds()),
            new XElement("MsgType", new XCData("text")), new XElement("Content", new XCData(reply)));
        return Content(res.ToString(SaveOptions.DisableFormatting), "application/xml", Encoding.UTF8);
    }

    public static bool VerifyWeChatSignature(string token, string? timestamp, string? nonce, string? signature)
    {
        if (string.IsNullOrEmpty(signature) || timestamp is null || nonce is null) return false;
        var parts = new[] { token, timestamp, nonce };
        Array.Sort(parts, StringComparer.Ordinal);
        var hash = Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(string.Concat(parts)))).ToLowerInvariant();
        return CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(hash), Encoding.ASCII.GetBytes(signature.ToLowerInvariant()));
    }
}
