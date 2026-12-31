using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MarkKe.Data;
using MarkKe.Notify;

namespace MarkKe.Tests;

/// <summary>通知引擎：通道設定、範本與規則、四個通道的發送、LINE／微信綁定與 webhook 簽章、租戶隔離。</summary>
public class NotifyTests : IClassFixture<ApiFactory>, IDisposable
{
    private readonly ApiFactory _f;
    private readonly List<IDisposable> _hosts = new();
    public NotifyTests(ApiFactory f) => _f = f;

    // 衍生的測試主機都有自己的背景排程，用完要釋放，否則會一直存取同一個資料庫
    public void Dispose() { foreach (var h in _hosts) h.Dispose(); }

    private static async Task<JsonElement> J(HttpResponseMessage r) => await r.Content.ReadFromJsonAsync<JsonElement>();

    /// <summary>假的外部服務：記錄收到的請求，依網址回應。</summary>
    private sealed class FakeHttp : HttpMessageHandler
    {
        public List<(string Url, string Body)> Calls { get; } = new();
        public Func<string, int, (HttpStatusCode, string)>? Responder { get; set; }
        private int _n;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct);
            try { body = JsonNode.Parse(body)!.ToJsonString(new JsonSerializerOptions { Encoder = global::System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }); }   // 讓中文以原文出現，方便比對
            catch (Exception) { /* 不是 JSON 就維持原樣 */ }
            lock (Calls) Calls.Add((request.RequestUri!.ToString(), body));
            var (code, text) = Responder?.Invoke(request.RequestUri!.ToString(), Interlocked.Increment(ref _n)) ?? (HttpStatusCode.OK, "{}");
            return new HttpResponseMessage(code) { Content = new StringContent(text, Encoding.UTF8, "application/json") };
        }
    }

    private sealed class FakeSmtp : ISmtpSender
    {
        public List<(string To, string Subject, string Body)> Sent { get; } = new();
        public bool Fail { get; set; }
        public Task SendAsync(JsonObject config, string to, string subject, string body, CancellationToken ct)
        {
            if (Fail) throw new InvalidOperationException("SMTP 連線失敗");
            lock (Sent) Sent.Add((to, subject, body));
            return Task.CompletedTask;
        }
    }

    private (WebApplicationFactory<Program> App, FakeHttp Http, FakeSmtp Smtp) Create()
    {
        var http = new FakeHttp();
        var smtp = new FakeSmtp();
        var app = _f.WithWebHostBuilder(b => b.ConfigureServices(s =>
        {
            s.AddHttpClient(NotifyHttp.ClientName).ConfigurePrimaryHttpMessageHandler(() => http);
            s.AddSingleton<ISmtpSender>(smtp);
        }));
        _hosts.Add(app);
        return (app, http, smtp);
    }

    /// <summary>在衍生的測試主機上登入（登入狀態存在各主機自己的快取，不能跨主機沿用）。</summary>
    private static async Task<HttpClient> LoginAsync(WebApplicationFactory<Program> app)
    {
        await PolicyTestHelper.SetAsync(app.Services, p => p.CaptchaEnabled = false);
        var client = app.CreateClient();
        var json = await (await client.PostAsJsonAsync("/login", new { username = "admin", password = "admin123", code = "", uuid = "" })).Content.ReadFromJsonAsync<JsonElement>();
        client.DefaultRequestHeaders.Authorization = new global::System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", json.GetProperty("token").GetString());
        return client;
    }

    private static async Task SaveChannel(HttpClient c, string type, bool enabled, object config)
    {
        var r = await J(await c.PutAsJsonAsync($"/notify/channel/{type}", new { enabled, config }));
        Assert.Equal(200, r.GetProperty("code").GetInt32());
    }

    private static async Task AddTemplate(HttpClient c, string code, string title = "待辦：{{subject}}", string content = "{{applicant}} 的 {{subject}} 需要你處理", string? link = "/todo/{{id}}", string? wechatId = null, string? wechatFields = null)
    {
        var r = await J(await c.PostAsJsonAsync("/notify/template", new { templateCode = code, templateName = code, titleTpl = title, contentTpl = content, linkTpl = link, weChatTemplateId = wechatId, weChatFieldsJson = wechatFields, status = "0" }));
        Assert.Equal(200, r.GetProperty("code").GetInt32());
    }

    private static async Task SetAdminEmail(IServiceProvider sp, string email)
    {
        using var scope = sp.CreateScope();
        await scope.ServiceProvider.GetRequiredService<MarkKeDbContext>().SysUsers.Where(u => u.UserName == "admin").ExecuteUpdateAsync(s => s.SetProperty(u => u.Email, email));
    }

    private static async Task<long> AdminId(IServiceProvider sp)
    {
        using var scope = sp.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<MarkKeDbContext>().SysUsers.Where(u => u.UserName == "admin").Select(u => u.UserId).SingleAsync();
    }

    // ------------------------------------------------------------------------------------------
    [Fact]
    public void Template_renderer_replaces_parameters_and_blanks_missing_ones()
    {
        var p = new Dictionary<string, string> { ["a"] = "甲", ["b.c"] = "乙" };
        Assert.Equal("甲-乙-", TemplateRenderer.Render("{{a}}-{{ b.c }}-{{missing}}", p));
        Assert.Equal("", TemplateRenderer.Render(null, p));
        Assert.Equal(new[] { "a", "b", "a2" }, TemplateRenderer.Names("{{a}}{{b}}{{a}}{{a2}}"));
    }

    [Fact]
    public async Task Channel_settings_mask_secrets_keep_them_when_blank_and_validate_before_enabling()
    {
        var (app, _, _) = Create();
        using var client = await LoginAsync(app);

        // 啟用前缺少必填欄位
        var bad = await J(await client.PutAsJsonAsync("/notify/channel/line", new { enabled = true, config = new { } }));
        Assert.Equal(500, bad.GetProperty("code").GetInt32());
        Assert.Contains("Channel access token", bad.GetProperty("msg").GetString());

        await SaveChannel(client, "line", true, new { channelAccessToken = "tok-123", channelSecret = "sec-456" });
        var list = await J(await client.GetAsync("/notify/channel/list"));
        var line = list.GetProperty("data").EnumerateArray().Single(x => x.GetProperty("channelType").GetString() == "line");
        Assert.True(line.GetProperty("enabled").GetBoolean());
        Assert.Equal("******", line.GetProperty("config").GetProperty("channelAccessToken").GetString());   // 不回傳明文
        Assert.Equal("/notify/webhook/line/default", line.GetProperty("webhook").GetString());

        // 機密欄位留空：沿用舊值；其他欄位照常更新
        await SaveChannel(client, "line", true, new { channelAccessToken = "", channelSecret = "******" });
        using (var scope = app.Services.CreateScope())
        {
            var row = await scope.ServiceProvider.GetRequiredService<NotifyDbContext>().Channels.SingleAsync(x => x.ChannelType == "line");
            Assert.Contains("tok-123", row.ConfigJson);
            Assert.Contains("sec-456", row.ConfigJson);
        }

        var port = await J(await client.PutAsJsonAsync("/notify/channel/email", new { enabled = false, config = new { port = "99999" } }));
        Assert.Equal(500, port.GetProperty("code").GetInt32());
        Assert.Equal(401, (await J(await app.CreateClient().GetAsync("/notify/channel/list"))).GetProperty("code").GetInt32());   // 未登入：HTTP 200 + code 401
    }

    [Fact]
    public async Task Template_and_rule_validation_and_dependencies()
    {
        var (app, _, _) = Create();
        using var client = await LoginAsync(app);

        await AddTemplate(client, "t.dep");
        var dup = await J(await client.PostAsJsonAsync("/notify/template", new { templateCode = "t.dep", templateName = "x", contentTpl = "x" }));
        Assert.Equal(500, dup.GetProperty("code").GetInt32());
        var badCode = await J(await client.PostAsJsonAsync("/notify/template", new { templateCode = "含 空白", templateName = "x", contentTpl = "x" }));
        Assert.Equal(500, badCode.GetProperty("code").GetInt32());
        var badJson = await J(await client.PostAsJsonAsync("/notify/template", new { templateCode = "t.json", templateName = "x", contentTpl = "x", weChatFieldsJson = "{壞" }));
        Assert.Contains("JSON", badJson.GetProperty("msg").GetString());

        // 規則：缺通道、缺收件對象、範本不存在都擋下
        object Rule(string tpl, string channels, string recipients) => new { ruleName = "r", eventCode = "notify.test", templateCode = tpl, channels, recipientsJson = recipients, enabled = true };
        Assert.Equal(500, (await J(await client.PostAsJsonAsync("/notify/rule", Rule("t.dep", "", "[{\"type\":\"user\",\"value\":\"1\"}]")))).GetProperty("code").GetInt32());
        Assert.Equal(500, (await J(await client.PostAsJsonAsync("/notify/rule", Rule("t.dep", "inapp", "[]")))).GetProperty("code").GetInt32());
        Assert.Equal(500, (await J(await client.PostAsJsonAsync("/notify/rule", Rule("no.such", "inapp", "[{\"type\":\"user\",\"value\":\"1\"}]")))).GetProperty("code").GetInt32());
        Assert.Equal(500, (await J(await client.PostAsJsonAsync("/notify/rule", Rule("t.dep", "fax", "[{\"type\":\"user\",\"value\":\"1\"}]")))).GetProperty("code").GetInt32());
        Assert.Equal(200, (await J(await client.PostAsJsonAsync("/notify/rule", Rule("t.dep", "inapp", "[{\"type\":\"user\",\"value\":\"1\"}]")))).GetProperty("code").GetInt32());

        // 範本被規則使用時不能刪、不能改代碼
        var tpl = (await J(await client.GetAsync("/notify/template/list?templateCode=t.dep"))).GetProperty("rows")[0];
        var del = await J(await client.DeleteAsync($"/notify/template/{tpl.GetProperty("templateId").GetInt64()}"));
        Assert.Contains("通知規則使用", del.GetProperty("msg").GetString());

        var events = await J(await client.GetAsync("/notify/rule/events"));
        Assert.Contains(events.GetProperty("data").EnumerateArray(), e => e.GetProperty("code").GetString() == "notify.test");
    }

    [Fact]
    public async Task Publish_event_sends_through_enabled_channels_and_logs_each_delivery()
    {
        var (app, http, smtp) = Create();
        using var client = await LoginAsync(app);
        await SetAdminEmail(app.Services, "admin@example.com");

        await client.DeleteAsync("/notify/log/clean");                                          // 同一個測試類別共用資料庫，先清掉其他測試留下的紀錄
        await SaveChannel(client, "line", false, new { });                                       // 確保 LINE 是未啟用
        await SaveChannel(client, "inapp", true, new { });
        await SaveChannel(client, "email", true, new { host = "smtp.example.com", port = "587" });
        await AddTemplate(client, "approve.todo");
        var rule = await J(await client.PostAsJsonAsync("/notify/rule", new
        {
            ruleName = "待辦通知", eventCode = "approve.todo", templateCode = "approve.todo", channels = "inapp,email,line",
            recipientsJson = "[{\"type\":\"param\",\"value\":\"approverId\"},{\"type\":\"caller\"}]", enabled = true
        }));
        Assert.Equal(200, rule.GetProperty("code").GetInt32());

        var adminId = await AdminId(app.Services);
        NotifyResult result;
        using (var scope = app.Services.CreateScope())
        {
            var notifier = scope.ServiceProvider.GetRequiredService<INotifier>();
            result = await notifier.PublishAsync("approve.todo", new Dictionary<string, string>
            {
                ["subject"] = "請假單", ["applicant"] = "小明", ["id"] = "88", ["approverId"] = adminId.ToString()
            }, [NotifyRecipient.User(adminId), NotifyRecipient.Mail("boss@example.com")]);
            // 沒有規則的事件什麼都不做
            Assert.Empty((await notifier.PublishAsync("no.rule.here")).Deliveries);
        }

        // admin（參數與呼叫端指定是同一人，只發一次）：站內信成功、Email 成功、LINE 通道未啟用被略過；另一個 Email 位址：站內信略過、Email 成功
        Assert.Equal(2, smtp.Sent.Count);
        Assert.Contains(smtp.Sent, m => m.To == "admin@example.com" && m.Subject == "待辦：請假單" && m.Body.Contains("小明 的 請假單 需要你處理") && m.Body.Contains("/todo/88"));
        Assert.Contains(smtp.Sent, m => m.To == "boss@example.com");
        Assert.Empty(http.Calls);                                  // LINE 沒啟用，不會打外部服務

        var inbox = await J(await client.GetAsync("/notify/inbox/list"));
        Assert.Equal(1, inbox.GetProperty("total").GetInt32());
        Assert.Equal("待辦：請假單", inbox.GetProperty("rows")[0].GetProperty("title").GetString());
        Assert.Equal(1, (await J(await client.GetAsync("/notify/inbox/unreadCount"))).GetProperty("data").GetInt32());
        await client.PutAsync("/notify/inbox/readAll", null);
        Assert.Equal(0, (await J(await client.GetAsync("/notify/inbox/unreadCount"))).GetProperty("data").GetInt32());

        Assert.Equal(2, result.Deliveries.Count(d => d.Channel == "email" && d.Status == "success"));
        Assert.Contains(result.Deliveries, d => d.Channel == "line" && d.Status == "skipped" && d.Error == "通道未啟用");
        Assert.Contains(result.Deliveries, d => d.Channel == "inapp" && d.Recipient != "" && d.Status == "skipped" && d.Error!.Contains("系統使用者"));

        var logs = await J(await client.GetAsync("/notify/log/list?status=skipped"));
        Assert.True(logs.GetProperty("total").GetInt32() >= 2);
        var failed = await J(await client.GetAsync("/notify/log/list?status=success&channelType=email"));
        Assert.Equal(2, failed.GetProperty("total").GetInt32());

        // 寄信失敗：記錄為 failed，不丟例外
        smtp.Fail = true;
        using (var scope = app.Services.CreateScope())
        {
            var r = await scope.ServiceProvider.GetRequiredService<INotifier>().SendTemplateAsync("approve.todo", [NotifyRecipient.Mail("x@example.com")], new Dictionary<string, string> { ["subject"] = "s" }, ["email"]);
            Assert.Equal(1, r.Failed);
            Assert.Equal("SMTP 連線失敗", r.Deliveries[0].Error);
        }
        Assert.Equal(1, (await J(await client.GetAsync("/notify/log/list?status=failed"))).GetProperty("total").GetInt32());
    }

    [Fact]
    public async Task Line_binding_through_webhook_then_push_message()
    {
        var (app, http, _) = Create();
        using var client = await LoginAsync(app);
        await SaveChannel(client, "line", true, new { channelAccessToken = "line-token", channelSecret = "line-secret" });

        string Body(string text, string userId = "Uabc") => JsonSerializer.Serialize(new { events = new object[] { new { type = "message", replyToken = "rt", source = new { userId }, message = new { type = "text", text } } } });
        async Task<HttpResponseMessage> Post(string body, string secret = "line-secret", string tenant = "default")
        {
            var req = new HttpRequestMessage(HttpMethod.Post, $"/notify/webhook/line/{tenant}") { Content = new StringContent(body, Encoding.UTF8, "application/json") };
            req.Headers.Add("X-Line-Signature", Convert.ToBase64String(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes(body))));
            return await app.CreateClient().SendAsync(req);
        }

        // 簽章錯、租戶不存在、通道設定缺金鑰
        Assert.Equal(HttpStatusCode.Unauthorized, (await Post(Body("123456"), secret: "wrong")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Post(Body("123456"), tenant: "nobody")).StatusCode);

        // 驗證用的空事件
        Assert.Equal(HttpStatusCode.OK, (await Post("{\"events\":[]}")).StatusCode);

        // 錯誤的綁定碼：回覆提示，不綁定
        Assert.Equal(HttpStatusCode.OK, (await Post(Body("654321"))).StatusCode);
        Assert.Contains(http.Calls, c => c.Url.EndsWith("/v2/bot/message/reply") && c.Body.Contains("不正確"));

        // 取得綁定碼 → 傳給官方帳號
        var code = (await J(await client.PostAsync("/notify/binding/code/line", null))).GetProperty("code2").GetString()!;
        Assert.Equal(6, code.Length);
        await Post(Body(code));
        Assert.Contains(http.Calls, c => c.Url.EndsWith("/v2/bot/message/reply") && c.Body.Contains("綁定成功"));
        var mine = (await J(await client.GetAsync("/notify/binding"))).GetProperty("data").EnumerateArray().Single(x => x.GetProperty("channelType").GetString() == "line");
        Assert.True(mine.GetProperty("bound").GetBoolean());

        // 綁定碼只能用一次
        var calls = http.Calls.Count;
        await Post(Body(code, "Uother"));
        Assert.Contains(http.Calls.Skip(calls), c => c.Body.Contains("不正確"));

        // 之後可以指名推播
        await AddTemplate(client, "line.t", "標題", "內容 {{x}}", null);
        using (var scope = app.Services.CreateScope())
        {
            var r = await scope.ServiceProvider.GetRequiredService<INotifier>().SendTemplateAsync("line.t", [NotifyRecipient.User(await AdminId(app.Services))], new Dictionary<string, string> { ["x"] = "測試" }, ["line"]);
            Assert.Equal(1, r.Success);
        }
        var push = http.Calls.Last(c => c.Url.EndsWith("/v2/bot/message/push"));
        var pushJson = JsonNode.Parse(push.Body)!;
        Assert.Equal("Uabc", pushJson["to"]!.ToString());
        Assert.Equal("標題\n內容 測試", pushJson["messages"]![0]!["text"]!.ToString());

        // LINE 回傳錯誤 → failed 並帶出原因
        http.Responder = (_, _) => (HttpStatusCode.BadRequest, "{\"message\":\"invalid token\"}");
        using (var scope = app.Services.CreateScope())
        {
            var r = await scope.ServiceProvider.GetRequiredService<INotifier>().SendTemplateAsync("line.t", [NotifyRecipient.User(await AdminId(app.Services))], channels: ["line"]);
            Assert.Equal(1, r.Failed);
            Assert.Contains("400", r.Deliveries[0].Error);
        }

        // 解除綁定後不再發送
        await client.DeleteAsync("/notify/binding/line");
        using (var scope = app.Services.CreateScope())
        {
            var r = await scope.ServiceProvider.GetRequiredService<INotifier>().SendTemplateAsync("line.t", [NotifyRecipient.User(await AdminId(app.Services))], channels: ["line"]);
            Assert.Equal(1, r.Skipped);
            Assert.Equal("使用者尚未綁定", r.Deliveries[0].Error);
        }
    }

    [Fact]
    public async Task WeChat_verification_binding_and_message_sending_with_token_refresh()
    {
        var (app, http, _) = Create();
        using var client = await LoginAsync(app);
        await SaveChannel(client, "wechat", true, new { appId = "wx1", appSecret = "s1", token = "wxtoken" });

        static string Sig(string token, string ts, string nonce)
        {
            var parts = new[] { token, ts, nonce }; Array.Sort(parts, StringComparer.Ordinal);
            return Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(string.Concat(parts)))).ToLowerInvariant();
        }

        // 伺服器設定驗證
        var ok = await app.CreateClient().GetAsync($"/notify/webhook/wechat/default?signature={Sig("wxtoken", "1", "n")}&timestamp=1&nonce=n&echostr=HELLO");
        Assert.Equal("HELLO", await ok.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.Unauthorized, (await app.CreateClient().GetAsync("/notify/webhook/wechat/default?signature=bad&timestamp=1&nonce=n&echostr=HELLO")).StatusCode);

        async Task<string> PostXml(string xml, string token = "wxtoken")
        {
            var r = await app.CreateClient().PostAsync($"/notify/webhook/wechat/default?signature={Sig(token, "2", "m")}&timestamp=2&nonce=m", new StringContent(xml, Encoding.UTF8, "text/xml"));
            Assert.Equal(HttpStatusCode.OK, r.StatusCode);
            return await r.Content.ReadAsStringAsync();
        }
        static string Msg(string text) => $"<xml><ToUserName><![CDATA[gh_me]]></ToUserName><FromUserName><![CDATA[oUser1]]></FromUserName><CreateTime>1</CreateTime><MsgType><![CDATA[text]]></MsgType><Content><![CDATA[{text}]]></Content></xml>";

        Assert.Equal("success", await PostXml(Msg("你好")));
        Assert.Contains("歡迎關注", await PostXml("<xml><ToUserName>gh_me</ToUserName><FromUserName>oUser1</FromUserName><MsgType>event</MsgType><Event>subscribe</Event></xml>"));
        Assert.Equal(HttpStatusCode.Unauthorized, (await app.CreateClient().PostAsync($"/notify/webhook/wechat/default?signature=bad&timestamp=2&nonce=m", new StringContent(Msg("x")))).StatusCode);
        // XML 外部實體不處理
        var xxe = await app.CreateClient().PostAsync($"/notify/webhook/wechat/default?signature={Sig("wxtoken", "2", "m")}&timestamp=2&nonce=m",
            new StringContent("<?xml version=\"1.0\"?><!DOCTYPE x [<!ENTITY e SYSTEM \"file:///etc/passwd\">]><xml><FromUserName>&e;</FromUserName></xml>", Encoding.UTF8, "text/xml"));
        Assert.Equal(HttpStatusCode.BadRequest, xxe.StatusCode);

        var code = (await J(await client.PostAsync("/notify/binding/code/wechat", null))).GetProperty("code2").GetString()!;
        Assert.Contains("綁定成功", await PostXml(Msg(code)));

        // 發送：先取 token；第一次發送回 42001（token 過期）→ 重新取得再送
        var tokenCalls = 0;
        http.Responder = (url, _) =>
        {
            if (url.Contains("/cgi-bin/token")) return (HttpStatusCode.OK, $"{{\"access_token\":\"AT{++tokenCalls}\",\"expires_in\":7200}}");
            if (url.Contains("access_token=AT1")) return (HttpStatusCode.OK, "{\"errcode\":42001,\"errmsg\":\"access_token expired\"}");
            return (HttpStatusCode.OK, "{\"errcode\":0,\"errmsg\":\"ok\"}");
        };
        await AddTemplate(client, "wx.custom", "標題", "內容", null);
        await AddTemplate(client, "wx.tpl", "請假待簽", "內容", "/x", wechatId: "TPL001", wechatFields: "{\"first\":\"{{title}}\",\"keyword1\":\"{{who}}\"}");
        var adminId = await AdminId(app.Services);
        using (var scope = app.Services.CreateScope())
        {
            var n = scope.ServiceProvider.GetRequiredService<INotifier>();
            var r1 = await n.SendTemplateAsync("wx.custom", [NotifyRecipient.User(adminId)], channels: ["wechat"]);
            Assert.Equal(1, r1.Success);
            Assert.Equal(2, tokenCalls);                                                      // 重新取得過一次
            var custom = http.Calls.Last(c => c.Url.Contains("/message/custom/send"));
            Assert.Equal("oUser1", JsonNode.Parse(custom.Body)!["touser"]!.ToString());
            Assert.Contains("access_token=AT2", custom.Url);

            var r2 = await n.SendTemplateAsync("wx.tpl", [NotifyRecipient.User(adminId)], new Dictionary<string, string> { ["title"] = "T", ["who"] = "王" }, ["wechat"]);
            Assert.Equal(1, r2.Success);
            Assert.Equal(2, tokenCalls);                                                      // 沿用快取的 token
            var tpl = JsonNode.Parse(http.Calls.Last(c => c.Url.Contains("/message/template/send")).Body)!;
            Assert.Equal("TPL001", tpl["template_id"]!.ToString());
            Assert.Equal("王", tpl["data"]!["keyword1"]!["value"]!.ToString());

            http.Responder = (_, _) => (HttpStatusCode.OK, "{\"errcode\":45015,\"errmsg\":\"response out of time limit\"}");
            var r3 = await n.SendTemplateAsync("wx.custom", [NotifyRecipient.User(adminId)], channels: ["wechat"]);
            Assert.Equal(1, r3.Failed);
            Assert.Contains("45015", r3.Deliveries[0].Error);
        }
    }

    [Fact]
    public async Task Test_send_works_before_channel_is_enabled_and_data_is_tenant_scoped()
    {
        var (app, _, smtp) = Create();
        using var client = await LoginAsync(app);
        await SetAdminEmail(app.Services, "admin@example.com");
        await SaveChannel(client, "email", false, new { host = "smtp.example.com" });          // 先不啟用
        var test = await J(await client.PostAsync("/notify/channel/email/test", null));
        Assert.Equal(200, test.GetProperty("code").GetInt32());
        Assert.Single(smtp.Sent);

        // 租戶隔離：換成另一個租戶，看不到這個租戶的設定與紀錄
        using var scope = app.Services.CreateScope();
        var tc = (MarkKe.Common.Abstractions.TenantContext)scope.ServiceProvider.GetRequiredService<MarkKe.Common.Abstractions.ITenantContext>();
        var db = scope.ServiceProvider.GetRequiredService<NotifyDbContext>();
        Assert.True(await db.Logs.CountAsync() > 0);
        tc.Use(9999);
        Assert.Equal(0, await db.Logs.CountAsync());
        Assert.Equal(0, await db.Channels.CountAsync());
    }

    [Fact]
    public async Task Deleting_a_tenant_also_deletes_its_notify_data()
    {
        var (app0, _, _) = Create();
        var multi = app0.WithWebHostBuilder(b => b.UseSetting("Tenant:Enabled", "true"));
        _hosts.Add(multi);
        await PolicyTestHelper.SetAsync(multi.Services, p => p.CaptchaEnabled = false);
        var platform = multi.CreateClient();
        var login = await J(await platform.PostAsJsonAsync("/login", new { username = "admin", password = "admin123", code = "", uuid = "" }));
        platform.DefaultRequestHeaders.Authorization = new global::System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", login.GetProperty("token").GetString());

        var created = await J(await platform.PostAsJsonAsync("/system/tenant", new { tenantCode = "notify-co", tenantName = "通知測試公司", adminUserName = "boss", adminPassword = "boss12345" }));
        Assert.Equal(200, created.GetProperty("code").GetInt32());
        await PolicyTestHelper.SetAsync(multi.Services, p => p.CaptchaEnabled = false, "notify-co");

        var boss = multi.CreateClient();
        var bl = await J(await boss.PostAsJsonAsync("/login", new { username = "boss", password = "boss12345", code = "", uuid = "", tenantCode = "notify-co" }));
        boss.DefaultRequestHeaders.Authorization = new global::System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", bl.GetProperty("token").GetString());
        await SaveChannel(boss, "inapp", true, new { });
        await AddTemplate(boss, "only.here");
        Assert.Equal(1, (await J(await boss.GetAsync("/notify/template/list"))).GetProperty("total").GetInt32());
        Assert.Equal(0, (await J(await platform.GetAsync("/notify/template/list?templateCode=only.here"))).GetProperty("total").GetInt32());   // 平台看不到租戶的範本

        var row = (await J(await platform.GetAsync("/system/tenant/list?tenantCode=notify-co"))).GetProperty("rows")[0];
        var id = row.GetProperty("tenantId").GetInt64();
        await platform.PutAsJsonAsync("/system/tenant/changeStatus", new { tenantId = id, status = "1" });
        Assert.Equal(200, (await J(await platform.DeleteAsync("/system/tenant/" + id))).GetProperty("code").GetInt32());

        using var scope = multi.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<NotifyDbContext>();
        Assert.Equal(0, await db.Templates.IgnoreQueryFilters().CountAsync(x => x.TenantId == id));
        Assert.Equal(0, await db.Channels.IgnoreQueryFilters().CountAsync(x => x.TenantId == id));
    }
}
