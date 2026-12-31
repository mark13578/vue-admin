using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MarkKe.Data;

namespace MarkKe.Tests;

/// <summary>部落格擴充模組：從資料夾（連同 Markdig）載入、後台管理、前台公開頁面、留言審核與防濫用、前端託管下的公開路徑。</summary>
public class BlogTests : IClassFixture<ApiFactory>, IDisposable
{
    private readonly ApiFactory _f;
    private readonly List<IDisposable> _hosts = new();
    public BlogTests(ApiFactory f) => _f = f;
    public void Dispose() { foreach (var h in _hosts) h.Dispose(); }

    private static string BlogDir => Path.Combine(AppContext.BaseDirectory, "ext-blog");
    private static async Task<JsonElement> J(HttpResponseMessage r) => await r.Content.ReadFromJsonAsync<JsonElement>();
    private static int Code(JsonElement j) => j.GetProperty("code").GetInt32();

    private WebApplicationFactory<Program> App(Action<IWebHostBuilder>? more = null, bool multi = false)
    {
        var app = _f.WithWebHostBuilder(b =>
        {
            b.UseSetting("Extensions:Path", BlogDir);
            if (multi) b.UseSetting("Tenant:Enabled", "true");
            more?.Invoke(b);
        });
        _hosts.Add(app);
        return app;
    }

    private static async Task<HttpClient> LoginAsync(WebApplicationFactory<Program> app, string user = "admin", string pwd = "admin123", string? tenant = null)
    {
        await PolicyTestHelper.SetAsync(app.Services, p => p.CaptchaEnabled = false, tenant);
        var client = app.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var json = await J(await client.PostAsJsonAsync("/login", new { username = user, password = pwd, code = "", uuid = "", tenantCode = tenant }));
        client.DefaultRequestHeaders.Authorization = new global::System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", json.GetProperty("token").GetString());
        return client;
    }

    private static async Task<long> NewArticle(HttpClient c, string title, string content = "內容", string status = "1", long? category = null, string[]? tags = null, bool pinned = false, bool allowComment = true, string? summary = null)
    {
        var r = await J(await c.PostAsJsonAsync("/blogadmin/article", new { title, content, status, categoryId = category, tagNames = tags, pinned, allowComment, summary }));
        Assert.Equal(200, Code(r));
        var list = await J(await c.GetAsync("/blogadmin/article/list?title=" + Uri.EscapeDataString(title)));
        return list.GetProperty("rows")[0].GetProperty("articleId").GetInt64();
    }

    [Fact]
    public async Task Module_loads_from_folder_with_its_dependency_and_adds_menus()
    {
        var app = App();
        var admin = await LoginAsync(app);
        var list = (await J(await admin.GetAsync("/system/extension/list"))).GetProperty("data").EnumerateArray().ToList();
        Assert.Contains(list, e => e.GetProperty("name").GetString() == "部落格" && e.GetProperty("loaded").GetBoolean());
        var routers = await admin.GetStringAsync("/getRouters");
        Assert.Contains("blogmgr", routers);
        Assert.Contains("custom/blog/article/index", routers);
        Assert.Equal(200, Code(await J(await admin.GetAsync("/blogadmin/article/list"))));
        Assert.Equal(401, Code(await J(await app.CreateClient().GetAsync("/blogadmin/article/list"))));   // 後台 API 需要登入
    }

    [Fact]
    public async Task Draft_is_hidden_published_is_visible_and_tags_and_categories_work()
    {
        var app = App();
        var admin = await LoginAsync(app);
        Assert.Equal(200, Code(await J(await admin.PostAsJsonAsync("/blogadmin/category", new { categoryName = "技術", orderNum = 1 }))));
        Assert.Equal(500, Code(await J(await admin.PostAsJsonAsync("/blogadmin/category", new { categoryName = "技術" }))));       // 重複
        var cats = await J(await admin.GetAsync("/blogadmin/category/optionselect"));
        var catId = cats.GetProperty("data")[0].GetProperty("categoryId").GetInt64();

        var draftId = await NewArticle(admin, "草稿文章", status: "0");
        var pubId = await NewArticle(admin, "已發布文章", "# 大標題\n\n**粗體** 與 `code`", category: catId, tags: ["dotnet", "Vue", "DOTNET"], summary: "這是摘要");
        var pinId = await NewArticle(admin, "置頂文章", pinned: true);

        var web = app.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var home = await web.GetStringAsync("/blog/default");
        Assert.True(home.Contains("已發布文章"), home);
        Assert.Contains("這是摘要", home);
        Assert.DoesNotContain("草稿文章", home);
        Assert.True(home.IndexOf("置頂文章") < home.IndexOf("已發布文章"));                               // 置頂排前面
        Assert.Equal(HttpStatusCode.NotFound, (await web.GetAsync($"/blog/default/post/{draftId}")).StatusCode);

        var post = await web.GetStringAsync($"/blog/default/post/{pubId}");
        Assert.Contains(">大標題</h1>", post);
        Assert.Contains("<strong>粗體</strong>", post);
        Assert.Contains("#dotnet", post);

        // 瀏覽次數增加
        await web.GetAsync($"/blog/default/post/{pubId}");
        var got = await J(await admin.GetAsync($"/blogadmin/article/list?title=已發布"));
        Assert.True(got.GetProperty("rows")[0].GetProperty("views").GetInt32() >= 2);

        // 分類、標籤、搜尋
        Assert.Contains("已發布文章", await web.GetStringAsync($"/blog/default?category={catId}"));
        Assert.DoesNotContain("置頂文章", await web.GetStringAsync($"/blog/default?category={catId}"));
        var tagId = (await J(await admin.GetAsync("/blogadmin/tag/list"))).GetProperty("rows").EnumerateArray().Single(t => t.GetProperty("tagName").GetString()!.ToLower() == "dotnet").GetProperty("tagId").GetInt64();
        Assert.Equal(2, (await J(await admin.GetAsync("/blogadmin/tag/list"))).GetProperty("total").GetInt32());   // dotnet 與 DOTNET 視為同一個
        Assert.Contains("已發布文章", await web.GetStringAsync($"/blog/default?tag={tagId}"));
        Assert.DoesNotContain("置頂文章", await web.GetStringAsync($"/blog/default?tag={tagId}"));
        Assert.Contains("置頂文章", await web.GetStringAsync("/blog/default?q=" + Uri.EscapeDataString("置頂")));
        Assert.DoesNotContain("已發布文章", await web.GetStringAsync("/blog/default?q=" + Uri.EscapeDataString("置頂")));

        // 分類有文章時不能刪；標籤刪除後文章仍在
        Assert.Contains("篇文章使用", (await J(await admin.DeleteAsync($"/blogadmin/category/{catId}"))).GetProperty("msg").GetString());
        Assert.Equal(200, Code(await J(await admin.DeleteAsync($"/blogadmin/tag/{tagId}"))));
        Assert.Contains("已發布文章", await web.GetStringAsync("/blog/default"));

        // 草稿改發布後出現；刪除文章後消失
        var detail = (await J(await admin.GetAsync($"/blogadmin/article/{draftId}"))).GetProperty("data");
        Assert.Equal(200, Code(await J(await admin.PutAsJsonAsync("/blogadmin/article", new { articleId = draftId, title = "草稿文章", content = "x", status = "1", allowComment = true }))));
        Assert.Contains("草稿文章", await web.GetStringAsync("/blog/default"));
        Assert.Equal(200, Code(await J(await admin.DeleteAsync($"/blogadmin/article/{draftId},{pinId}"))));
        Assert.DoesNotContain("草稿文章", await web.GetStringAsync("/blog/default"));
        Assert.Equal(500, Code(await J(await admin.PostAsJsonAsync("/blogadmin/article", new { title = "", content = "x" }))));
        Assert.Equal(500, Code(await J(await admin.PostAsJsonAsync("/blogadmin/article", new { title = "t", content = "x", cover = "javascript:alert(1)" }))));
        _ = detail;
    }

    [Fact]
    public async Task Markdown_cannot_inject_scripts_or_unsafe_links_and_user_text_is_encoded()
    {
        var app = App();
        var admin = await LoginAsync(app);
        var md = "<script>alert(1)</script>\n\n[點我](javascript:alert(2))\n\n![x](javascript:alert(3))\n\n<img src=x onerror=alert(4)>\n\n[好連結](https://example.com)";
        var prev = (await J(await admin.PostAsJsonAsync("/blogadmin/article/preview", new { content = md }))).GetProperty("data").GetString()!;
        Assert.DoesNotContain("<script", prev);
        Assert.DoesNotContain("javascript:", prev);
        Assert.DoesNotContain("<img src=x", prev);
        Assert.Contains("https://example.com", prev);

        var id = await NewArticle(admin, "<b>標題</b>", md, summary: "<i>摘要</i>");
        var web = app.CreateClient();
        var home = await web.GetStringAsync("/blog/default");
        Assert.DoesNotContain("<b>標題</b>", home);
        Assert.Contains("&lt;b&gt;標題&lt;/b&gt;", home);
        var page = await web.GetStringAsync($"/blog/default/post/{id}");
        Assert.DoesNotContain("<script>alert(1)", page);
    }

    [Fact]
    public async Task Comments_need_approval_and_are_protected_against_abuse()
    {
        var app = App();
        var admin = await LoginAsync(app);
        var id = await NewArticle(admin, "可留言", "x");
        var closed = await NewArticle(admin, "不可留言", "x", allowComment: false);
        var web = app.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        async Task<HttpResponseMessage> Send(long article, string nick, string content, string website = "")
            => await web.PostAsync($"/blog/default/post/{article}/comment", new FormUrlEncodedContent(new Dictionary<string, string> { ["nickname"] = nick, ["email"] = "", ["content"] = content, ["website"] = website }));

        var r = await Send(id, "<u>訪客</u>", "第一則留言");
        Assert.Equal(HttpStatusCode.Redirect, r.StatusCode);
        Assert.Contains("msg=pending", r.Headers.Location!.ToString());
        Assert.DoesNotContain("第一則留言", await web.GetStringAsync($"/blog/default/post/{id}"));      // 待審核看不到

        var list = await J(await admin.GetAsync("/blogadmin/comment/list?status=0"));
        Assert.Equal(1, list.GetProperty("total").GetInt32());
        var cid = list.GetProperty("rows")[0].GetProperty("commentId").GetInt64();
        Assert.Equal(200, Code(await J(await admin.PutAsync($"/blogadmin/comment/approve/{cid}", null))));
        var page = await web.GetStringAsync($"/blog/default/post/{id}");
        Assert.Contains("第一則留言", page);
        Assert.Contains("&lt;u&gt;訪客&lt;/u&gt;", page);                                              // 暱稱已編碼
        Assert.DoesNotContain("<u>訪客</u>", page);

        // 蜜罐、空白、太長、關閉留言
        Assert.Contains("msg=ok", (await Send(id, "機器人", "垃圾", website: "http://spam")).Headers.Location!.ToString());
        Assert.Contains("msg=invalid", (await Send(id, " ", "x")).Headers.Location!.ToString());
        Assert.Contains("msg=invalid", (await Send(id, "a", new string('x', 1001))).Headers.Location!.ToString());
        Assert.Contains("msg=invalid", (await Send(closed, "a", "x")).Headers.Location!.ToString());
        Assert.Equal(1, (await J(await admin.GetAsync("/blogadmin/comment/list"))).GetProperty("total").GetInt32());   // 只有第一則寫入

        // 同一個 IP 10 分鐘最多 5 則（已用 1 則）
        for (var i = 0; i < 4; i++) Assert.Contains("msg=pending", (await Send(id, "甲", "留言" + i)).Headers.Location!.ToString());
        Assert.Contains("msg=toomany", (await Send(id, "甲", "第六則")).Headers.Location!.ToString());

        Assert.Equal(200, Code(await J(await admin.DeleteAsync($"/blogadmin/comment/{cid}"))));
        Assert.DoesNotContain("第一則留言", await web.GetStringAsync($"/blog/default/post/{id}"));
    }

    [Fact]
    public async Task Auto_approve_setting_shows_comments_immediately()
    {
        var app = App(b => b.UseSetting("Blog:CommentsRequireApproval", "false"));
        var admin = await LoginAsync(app);
        var id = await NewArticle(admin, "免審核", "x");
        var web = app.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var r = await web.PostAsync($"/blog/default/post/{id}/comment", new FormUrlEncodedContent(new Dictionary<string, string> { ["nickname"] = "乙", ["content"] = "立刻顯示" }));
        Assert.Contains("msg=ok", r.Headers.Location!.ToString());
        Assert.Contains("立刻顯示", await web.GetStringAsync($"/blog/default/post/{id}"));
    }

    [Fact]
    public async Task Root_redirects_feed_works_and_unknown_tenant_is_404()
    {
        var app = App();
        var admin = await LoginAsync(app);
        await NewArticle(admin, "訂閱測試", "x");
        var web = app.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var root = await web.GetAsync("/blog");
        Assert.Equal(HttpStatusCode.Redirect, root.StatusCode);
        Assert.Equal("/blog/default", root.Headers.Location!.ToString());

        var feed = await web.GetAsync("/blog/default/feed.xml");
        Assert.True(feed.Content.Headers.ContentType!.MediaType == "application/rss+xml", await feed.Content.ReadAsStringAsync());
        var xml = await feed.Content.ReadAsStringAsync();
        Assert.Contains("<title>訂閱測試</title>", xml);
        global::System.Xml.Linq.XDocument.Parse(xml);                                                          // 是合法的 XML

        Assert.Equal(HttpStatusCode.NotFound, (await web.GetAsync("/blog/no-such-tenant")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await web.GetAsync("/blog/default/post/999999")).StatusCode);
    }

    [Fact]
    public async Task Each_tenant_has_its_own_blog_and_deleting_the_tenant_removes_it()
    {
        var app = App(multi: true);
        var platform = await LoginAsync(app);
        await NewArticle(platform, "平台的文章", "x");

        Assert.Equal(200, Code(await J(await platform.PostAsJsonAsync("/system/tenant", new { tenantCode = "blog-co", tenantName = "部落格公司", adminUserName = "boss", adminPassword = "boss12345" }))));
        var boss = await LoginAsync(app, "boss", "boss12345", "blog-co");
        await NewArticle(boss, "公司的文章", "x");

        var web = app.CreateClient();
        var a = await web.GetStringAsync("/blog/default");
        var b = await web.GetStringAsync("/blog/blog-co");
        Assert.Contains("平台的文章", a); Assert.DoesNotContain("公司的文章", a);
        Assert.Contains("公司的文章", b); Assert.DoesNotContain("平台的文章", b);
        Assert.Contains("部落格公司", b);                                                               // 標題用租戶名稱
        Assert.Equal(1, (await J(await boss.GetAsync("/blogadmin/article/list"))).GetProperty("total").GetInt32());

        var row = (await J(await platform.GetAsync("/system/tenant/list?tenantCode=blog-co"))).GetProperty("rows")[0];
        var tid = row.GetProperty("tenantId").GetInt64();
        await platform.PutAsJsonAsync("/system/tenant/changeStatus", new { tenantId = tid, status = "1" });
        Assert.Equal(HttpStatusCode.NotFound, (await web.GetAsync("/blog/blog-co")).StatusCode);        // 停用的租戶看不到
        Assert.Equal(200, Code(await J(await platform.DeleteAsync("/system/tenant/" + tid))));
        using var scope = app.Services.CreateScope();
        var left = await scope.ServiceProvider.GetRequiredService<MarkKeDbContext>().Database.SqlQuery<int>($"SELECT COUNT(*) AS \"Value\" FROM blog_article WHERE tenant_id = {tid}").SingleAsync();
        Assert.Equal(0, left);
    }

    [Fact]
    public async Task Public_pages_are_not_swallowed_by_the_frontend_fallback_when_hosting_the_ui()
    {
        var www = Path.Combine(Path.GetTempPath(), $"markke-www-{Guid.NewGuid():N}");
        Directory.CreateDirectory(www);
        File.WriteAllText(Path.Combine(www, "index.html"), "<html><body>MarkKe-UI</body></html>");
        try
        {
            var app = App(b => b.UseWebRoot(www));
            var web = app.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
            // 前端路由照舊回 index.html
            Assert.Contains("MarkKe-UI", await web.GetStringAsync("/system/user"));
            // 後台選單路徑 blogmgr 是前端路由（不是公開頁）
            Assert.Contains("MarkKe-UI", await web.GetStringAsync("/blogmgr/article"));
            // /blog 是公開頁面，由模組處理
            var home = await web.GetStringAsync("/blog/default");
            Assert.DoesNotContain("MarkKe-UI", home);
            Assert.Contains("<html lang=\"zh-Hant\">", home);
            Assert.Equal("/blog/default", (await web.GetAsync("/blog")).Headers.Location!.ToString());
            // 後台 API 仍然只在 /prod-api 之下
            Assert.Contains("MarkKe-UI", await web.GetStringAsync("/blogadmin/article/list"));
        }
        finally { try { Directory.Delete(www, true); } catch { } }
    }

    // ------------------------------------------------------------------------------------------ 補齊的功能
    [Fact]
    public async Task Rich_text_articles_are_sanitized_but_keep_formatting()
    {
        var app = App();
        var admin = await LoginAsync(app);
        var html = "<h2>標題</h2><p class=\"ql-align-center\">置中 <strong>粗體</strong></p><script>alert(1)</script><p onclick=\"alert(2)\">點</p>"
                 + "<a href=\"javascript:alert(3)\">壞連結</a> <a href=\"https://example.com\" target=\"_blank\">好連結</a><iframe src=\"https://evil\"></iframe><img src=\"x\" onerror=\"alert(4)\"><p style=\"position:fixed\">樣式</p>";
        var prev = (await J(await admin.PostAsJsonAsync("/blogadmin/article/preview", new { content = html, contentType = "html" }))).GetProperty("data").GetString()!;
        Assert.DoesNotContain("<script", prev); Assert.DoesNotContain("onclick", prev); Assert.DoesNotContain("javascript:", prev);
        Assert.DoesNotContain("<iframe", prev); Assert.DoesNotContain("onerror", prev); Assert.DoesNotContain("position:fixed", prev);
        Assert.Contains("ql-align-center", prev);                     // 對齊用的 class 保留
        Assert.Contains("<strong>粗體</strong>", prev);
        Assert.Contains("rel=\"noopener noreferrer nofollow\"", prev);  // 新分頁連結自動加 rel

        var r = await J(await admin.PostAsJsonAsync("/blogadmin/article", new { title = "富文本文章", content = html, contentType = "html", status = "1" }));
        Assert.Equal(200, Code(r));
        var id = (await J(await admin.GetAsync("/blogadmin/article/list?title=富文本"))).GetProperty("rows")[0].GetProperty("articleId").GetInt64();
        var page = await app.CreateClient().GetStringAsync($"/blog/default/post/{id}");
        Assert.DoesNotContain("alert(", page);
        Assert.Contains("<h2>標題</h2>", page);
        var back = (await J(await admin.GetAsync($"/blogadmin/article/{id}"))).GetProperty("data");
        Assert.Equal("html", back.GetProperty("contentType").GetString());      // 後台編輯時拿回的是原文
    }

    [Fact]
    public async Task Essays_have_their_own_timeline_with_draft_and_pinned_support()
    {
        var app = App();
        var admin = await LoginAsync(app);
        Assert.Equal(200, Code(await J(await admin.PostAsJsonAsync("/blogadmin/essay", new { content = "第一則 **隨筆**", status = "1" }))));
        Assert.Equal(200, Code(await J(await admin.PostAsJsonAsync("/blogadmin/essay", new { content = "草稿隨筆", status = "0" }))));
        Assert.Equal(200, Code(await J(await admin.PostAsJsonAsync("/blogadmin/essay", new { content = "置頂隨筆", status = "1", pinned = true }))));
        Assert.Equal(500, Code(await J(await admin.PostAsJsonAsync("/blogadmin/essay", new { content = "   " }))));
        Assert.Equal(500, Code(await J(await admin.PostAsJsonAsync("/blogadmin/essay", new { content = new string('x', 4001) }))));

        var web = app.CreateClient();
        var page = await web.GetStringAsync("/blog/default/essays");
        Assert.Contains("<strong>隨筆</strong>", page);
        Assert.DoesNotContain("草稿隨筆", page);
        Assert.True(page.IndexOf("置頂隨筆") < page.IndexOf("第一則"));
        Assert.DoesNotContain("<script", await ScriptEssay(admin, web));

        var draft = (await J(await admin.GetAsync("/blogadmin/essay/list?keyword=草稿"))).GetProperty("rows")[0];
        var id = draft.GetProperty("essayId").GetInt64();
        Assert.Equal(200, Code(await J(await admin.PutAsJsonAsync("/blogadmin/essay", new { essayId = id, content = "草稿隨筆", status = "1" }))));
        Assert.Contains("草稿隨筆", await web.GetStringAsync("/blog/default/essays"));
        Assert.Equal(200, Code(await J(await admin.DeleteAsync("/blogadmin/essay/" + id))));
        Assert.DoesNotContain("草稿隨筆", await web.GetStringAsync("/blog/default/essays"));
        Assert.Contains("/essays", await web.GetStringAsync("/blog/default"));       // 導覽列有隨筆
    }

    private static async Task<string> ScriptEssay(HttpClient admin, HttpClient web)
    {
        await admin.PostAsJsonAsync("/blogadmin/essay", new { content = "<script>alert(1)</script> [x](javascript:alert(2))", status = "1" });
        return await web.GetStringAsync("/blog/default/essays");
    }

    [Fact]
    public async Task Guestbook_supports_nested_replies_author_replies_and_likes()
    {
        var app = App();
        var admin = await LoginAsync(app);
        var web = app.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var article = await NewArticle(admin, "有留言的文章", "x");

        async Task<HttpResponseMessage> Say(string url, string nick, string text, long? parent = null)
        {
            var form = new Dictionary<string, string> { ["nickname"] = nick, ["content"] = text };
            if (parent is not null) form["parentId"] = parent.ToString()!;
            return await web.PostAsync(url, new FormUrlEncodedContent(form));
        }

        // 留言板的留言需審核；通過後出現，文章頁看不到
        Assert.Contains("msg=pending", (await Say("/blog/default/guestbook/comment", "訪客甲", "留言板第一則")).Headers.Location!.ToString());
        Assert.DoesNotContain("留言板第一則", await web.GetStringAsync("/blog/default/guestbook"));
        var list = await J(await admin.GetAsync("/blogadmin/comment/list?scope=board"));
        Assert.Equal(1, list.GetProperty("total").GetInt32());
        Assert.Equal("（留言板）", list.GetProperty("rows")[0].GetProperty("articleTitle").GetString());
        var first = list.GetProperty("rows")[0].GetProperty("commentId").GetInt64();
        await admin.PutAsync($"/blogadmin/comment/approve/{first}", null);
        Assert.Contains("留言板第一則", await web.GetStringAsync("/blog/default/guestbook"));
        Assert.DoesNotContain("留言板第一則", await web.GetStringAsync($"/blog/default/post/{article}"));
        Assert.Equal(0, (await J(await admin.GetAsync($"/blogadmin/comment/list?articleId={article}"))).GetProperty("total").GetInt32());

        // 回覆表單預填；訪客回覆審核後出現在同一串；回覆「回覆」時歸到同一個頂層
        Assert.Contains($"name=\"parentId\" value=\"{first}\"", await web.GetStringAsync($"/blog/default/guestbook?reply={first}"));
        Assert.Contains("msg=pending", (await Say("/blog/default/guestbook/comment", "訪客乙", "回覆第一則", first)).Headers.Location!.ToString());
        var reply1 = (await J(await admin.GetAsync("/blogadmin/comment/list?scope=board&status=0"))).GetProperty("rows")[0].GetProperty("commentId").GetInt64();
        await admin.PutAsync($"/blogadmin/comment/approve/{reply1}", null);
        Assert.Contains("msg=pending", (await Say("/blog/default/guestbook/comment", "訪客丙", "回覆乙", reply1)).Headers.Location!.ToString());
        var reply2 = (await J(await admin.GetAsync("/blogadmin/comment/list?scope=board&status=0"))).GetProperty("rows")[0].GetProperty("commentId").GetInt64();
        await admin.PutAsync($"/blogadmin/comment/approve/{reply2}", null);

        // 站長回覆：直接顯示並標示站長
        Assert.Equal(200, Code(await J(await admin.PostAsJsonAsync("/blogadmin/comment/reply", new { parentId = first, content = "站長回覆" }))));
        var board = await web.GetStringAsync("/blog/default/guestbook");
        Assert.Contains("站長回覆", board); Assert.Contains("站長</span>", board);
        Assert.Contains("回覆 @訪客乙", board);                                                       // 回覆的回覆標示對象
        Assert.Single(global::System.Text.RegularExpressions.Regex.Matches(board, "class=\"thread\""));   // 全部在同一串
        Assert.Equal(2, global::System.Text.RegularExpressions.Regex.Matches(board, "<div class=\"comment reply\"").Count - 1);

        // 不能回覆不存在或別處的留言
        Assert.Contains("msg=invalid", (await Say("/blog/default/guestbook/comment", "壞人", "x", 999999)).Headers.Location!.ToString());
        Assert.Contains("msg=invalid", (await Say($"/blog/default/post/{article}/comment", "壞人", "x", first)).Headers.Location!.ToString());   // 留言板的留言不能在文章底下回覆

        // 按讚：同一個 IP 只算一次
        var like1 = await web.PostAsync($"/blog/default/like/{first}", null);
        Assert.DoesNotContain("msg=liked", like1.Headers.Location!.ToString());
        var like2 = await web.PostAsync($"/blog/default/like/{first}", null);
        Assert.Contains("msg=liked", like2.Headers.Location!.ToString());
        Assert.Contains("👍 1", await web.GetStringAsync("/blog/default/guestbook"));
        Assert.Equal(HttpStatusCode.NotFound, (await web.PostAsync("/blog/default/like/999999", null)).StatusCode);

        // 刪除頂層留言，底下的回覆一併刪除
        Assert.Equal(200, Code(await J(await admin.DeleteAsync($"/blogadmin/comment/{first}"))));
        Assert.Equal(0, (await J(await admin.GetAsync("/blogadmin/comment/list?scope=board"))).GetProperty("total").GetInt32());
        Assert.Contains("/guestbook", await web.GetStringAsync("/blog/default"));                  // 導覽列有留言板
    }

    [Fact]
    public async Task Friend_links_are_validated_and_shown_safely()
    {
        var app = App();
        var admin = await LoginAsync(app);
        Assert.Equal(500, Code(await J(await admin.PostAsJsonAsync("/blogadmin/link", new { linkName = "壞", url = "javascript:alert(1)" }))));
        Assert.Equal(500, Code(await J(await admin.PostAsJsonAsync("/blogadmin/link", new { linkName = "壞", url = "/relative" }))));
        Assert.Equal(500, Code(await J(await admin.PostAsJsonAsync("/blogadmin/link", new { linkName = "", url = "https://a.com" }))));
        Assert.Equal(200, Code(await J(await admin.PostAsJsonAsync("/blogadmin/link", new { linkName = "好朋友 <b>", url = "https://friend.example.com", description = "說明", orderNum = 1 }))));
        Assert.Equal(200, Code(await J(await admin.PostAsJsonAsync("/blogadmin/link", new { linkName = "停用的", url = "https://off.example.com", status = "1" }))));

        var home = await app.CreateClient().GetStringAsync("/blog/default");
        Assert.Contains("https://friend.example.com", home);
        Assert.Contains("rel=\"noopener noreferrer nofollow\"", home);
        Assert.Contains("好朋友 &lt;b&gt;", home);
        Assert.DoesNotContain("off.example.com", home);

        var row = (await J(await admin.GetAsync("/blogadmin/link/list?linkName=停用"))).GetProperty("rows")[0];
        Assert.Equal(200, Code(await J(await admin.DeleteAsync("/blogadmin/link/" + row.GetProperty("linkId").GetInt64()))));
    }

    [Fact]
    public async Task File_upload_is_restricted_served_publicly_and_deleted_from_disk()
    {
        var app = App(b => b.UseSetting("Blog:MaxUploadMb", "1"));
        var admin = await LoginAsync(app);
        static MultipartFormDataContent Form(string name, byte[] bytes) { var c = new MultipartFormDataContent(); c.Add(new ByteArrayContent(bytes), "file", name); return c; }

        // 危險或不支援的類型、過大的檔案、空檔案
        foreach (var bad in new[] { "x.svg", "x.html", "x.exe", "x.aspx", "noext" })
            Assert.Equal(500, Code(await J(await admin.PostAsync("/blogadmin/file/upload", Form(bad, [1, 2, 3])))));
        Assert.Contains("不可超過 1 MB", (await J(await admin.PostAsync("/blogadmin/file/upload", Form("big.png", new byte[2 * 1024 * 1024])))).GetProperty("msg").GetString());
        Assert.Equal(500, Code(await J(await admin.PostAsync("/blogadmin/file/upload", Form("empty.png", [])))));
        Assert.Equal(401, Code(await J(await app.CreateClient().PostAsync("/blogadmin/file/upload", Form("a.png", [1])))));

        // 成功：路徑穿越的檔名只留最後一段，實際檔名是新產生的
        var ok = await J(await admin.PostAsync("/blogadmin/file/upload", Form("../../evil/圖片.PNG", new byte[] { 1, 2, 3, 4 })));
        Assert.Equal(200, Code(ok));
        var data = ok.GetProperty("data");
        var url = data.GetProperty("url").GetString()!;
        Assert.Equal("圖片.PNG", data.GetProperty("fileName").GetString());
        Assert.StartsWith("/profile/blog/", url);
        Assert.DoesNotContain("..", url);
        Assert.EndsWith(".png", url);

        // 公開網址可直接讀取（前台頁面與文章要用）
        var served = await app.CreateClient().GetAsync(url);
        Assert.Equal(HttpStatusCode.OK, served.StatusCode);
        Assert.Equal(new byte[] { 1, 2, 3, 4 }, await served.Content.ReadAsByteArrayAsync());

        var list = await J(await admin.GetAsync("/blogadmin/file/list?type=image"));
        Assert.Equal(1, list.GetProperty("total").GetInt32());
        Assert.Equal(0, (await J(await admin.GetAsync("/blogadmin/file/list?type=other"))).GetProperty("total").GetInt32());

        // 刪除：資料與實體檔案都移除
        var id = list.GetProperty("rows")[0].GetProperty("fileId").GetInt64();
        Assert.Equal(200, Code(await J(await admin.DeleteAsync("/blogadmin/file/" + id))));
        Assert.Equal(HttpStatusCode.NotFound, (await app.CreateClient().GetAsync(url)).StatusCode);
    }

    [Fact]
    public async Task Attachments_and_category_cover_are_validated_and_displayed()
    {
        var app = App();
        var admin = await LoginAsync(app);
        var bad = await J(await admin.PostAsJsonAsync("/blogadmin/article", new { title = "t", content = "x", attachments = new[] { new { name = "壞", url = "javascript:alert(1)" } } }));
        Assert.Equal(500, Code(bad));
        Assert.Equal(500, Code(await J(await admin.PostAsJsonAsync("/blogadmin/article", new { title = "t", content = "x", attachments = Enumerable.Range(0, 11).Select(i => new { name = "f" + i, url = "/profile/a" + i }) }))));

        Assert.Equal(500, Code(await J(await admin.PostAsJsonAsync("/blogadmin/category", new { categoryName = "壞圖", cover = "javascript:alert(1)" }))));
        Assert.Equal(200, Code(await J(await admin.PostAsJsonAsync("/blogadmin/category", new { categoryName = "有圖", cover = "/profile/blog/cat.png" }))));
        var catId = (await J(await admin.GetAsync("/blogadmin/category/list"))).GetProperty("rows")[0].GetProperty("categoryId").GetInt64();

        var id = await NewArticle(admin, "有附件", "x", category: catId);
        Assert.Equal(200, Code(await J(await admin.PutAsJsonAsync("/blogadmin/article", new { articleId = id, title = "有附件", content = "x", status = "1", categoryId = catId, attachments = new[] { new { name = "報告 <1>.pdf", url = "/profile/blog/1/r.pdf" } } }))));
        var web = app.CreateClient();
        var page = await web.GetStringAsync($"/blog/default/post/{id}");
        Assert.Contains("href=\"/profile/blog/1/r.pdf\"", page);
        Assert.Contains("報告 &lt;1&gt;.pdf", page);
        var back = (await J(await admin.GetAsync($"/blogadmin/article/{id}"))).GetProperty("data");
        Assert.Equal(1, back.GetProperty("attachments").GetArrayLength());
        Assert.Contains("/profile/blog/cat.png", await web.GetStringAsync($"/blog/default?category={catId}"));
    }

    // ------------------------------------------------------------------------------------------ IP 追蹤、黑名單、保留期限、檔案儲存
    [Fact]
    public void SigV4_matches_the_official_AWS_example()
    {
        // AWS S3 文件「Signature Calculations for the Authorization Header」的 GET Object 範例
        var headers = new SortedDictionary<string, string>(StringComparer.Ordinal)
        {
            ["host"] = "examplebucket.s3.amazonaws.com", ["range"] = "bytes=0-9",
            ["x-amz-content-sha256"] = "e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855", ["x-amz-date"] = "20130524T000000Z"
        };
        var auth = MarkKe.Blog.SigV4.Authorization("GET", "/test.txt", headers, headers["x-amz-content-sha256"], "AKIAIOSFODNN7EXAMPLE",
            "wJalrXUtnFEMI/K7MDENG/bPxRfiCYEXAMPLEKEY", "us-east-1", "s3", new DateTime(2013, 5, 24, 0, 0, 0, DateTimeKind.Utc));
        Assert.Equal("AWS4-HMAC-SHA256 Credential=AKIAIOSFODNN7EXAMPLE/20130524/us-east-1/s3/aws4_request, SignedHeaders=host;range;x-amz-content-sha256;x-amz-date, "
                     + "Signature=f0e8bdb87c964420e857bd35b5d6ed310bd44f0170aba48dd91039c6036bdb41", auth);
    }

    [Fact]
    public async Task Comments_record_ip_and_user_agent_and_blocked_visitors_cannot_comment()
    {
        var app = App();
        var admin = await LoginAsync(app);
        var web = app.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        web.DefaultRequestHeaders.UserAgent.ParseAdd("TestBrowser/1.0");
        var id = await NewArticle(admin, "追蹤用", "x");
        Task<HttpResponseMessage> Say(string nick) => web.PostAsync($"/blog/default/post/{id}/comment", new FormUrlEncodedContent(new Dictionary<string, string> { ["nickname"] = nick, ["content"] = "內容" }));

        Assert.Contains("msg=pending", (await Say("甲")).Headers.Location!.ToString());
        var row = (await J(await admin.GetAsync($"/blogadmin/comment/list?articleId={id}"))).GetProperty("rows")[0];
        Assert.Contains("TestBrowser/1.0", row.GetProperty("userAgent").GetString());
        var ip = row.GetProperty("ip").GetString()!;
        Assert.False(string.IsNullOrEmpty(ip));

        // 封鎖暱稱與 IP
        Assert.Equal(200, Code(await J(await admin.PostAsJsonAsync("/blogadmin/block", new { kind = "nickname", value = "壞人", reason = "廣告" }))));
        Assert.Equal(500, Code(await J(await admin.PostAsJsonAsync("/blogadmin/block", new { kind = "nickname", value = "壞人" }))));      // 重複
        Assert.Equal(500, Code(await J(await admin.PostAsJsonAsync("/blogadmin/block", new { kind = "x", value = "y" }))));
        Assert.Contains("msg=blocked", (await Say("壞人")).Headers.Location!.ToString());
        Assert.Contains("msg=pending", (await Say("好人")).Headers.Location!.ToString());
        Assert.Equal(200, Code(await J(await admin.PostAsJsonAsync("/blogadmin/block", new { kind = "ip", value = ip }))));
        Assert.Contains("msg=blocked", (await Say("好人2")).Headers.Location!.ToString());          // 同一個 IP 全擋
        var blocks = (await J(await admin.GetAsync("/blogadmin/block/list"))).GetProperty("rows");
        Assert.Equal(2, blocks.GetArrayLength());
        foreach (var b in blocks.EnumerateArray()) Assert.Equal(200, Code(await J(await admin.DeleteAsync("/blogadmin/block/" + b.GetProperty("blockId").GetInt64()))));
        Assert.Contains("msg=pending", (await Say("好人3")).Headers.Location!.ToString());          // 解除後可以留言
    }

    [Fact]
    public async Task Retention_clears_ip_and_user_agent_of_old_comments_but_keeps_the_comment()
    {
        var app = App(b => b.UseSetting("Blog:CommentRetentionDays", "30"));
        var admin = await LoginAsync(app);
        var web = app.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var id = await NewArticle(admin, "保留期限", "x");
        foreach (var n in new[] { "舊留言", "新留言" })
            await web.PostAsync($"/blog/default/post/{id}/comment", new FormUrlEncodedContent(new Dictionary<string, string> { ["nickname"] = n, ["content"] = n }));

        using (var scope = app.Services.CreateScope())
            await scope.ServiceProvider.GetRequiredService<MarkKeDbContext>().Database.ExecuteSqlRawAsync("UPDATE blog_comment SET create_time = '2020-01-01 00:00:00' WHERE nickname = '舊留言'");

        var svc = app.Services.GetServices<Microsoft.Extensions.Hosting.IHostedService>().Single(s => s.GetType().Name == "CommentRetentionService");
        var purged = await (Task<int>)svc.GetType().GetMethod("PurgeAsync")!.Invoke(svc, [CancellationToken.None])!;
        Assert.True(purged >= 1);

        var rows = (await J(await admin.GetAsync($"/blogadmin/comment/list?articleId={id}"))).GetProperty("rows").EnumerateArray().ToList();
        var old = rows.Single(r => r.GetProperty("nickname").GetString() == "舊留言");
        var fresh = rows.Single(r => r.GetProperty("nickname").GetString() == "新留言");
        Assert.False(old.TryGetProperty("ip", out var oldIp) && oldIp.ValueKind != JsonValueKind.Null);           // 空值的欄位不會出現在 JSON
        Assert.False(old.TryGetProperty("userAgent", out var oldUa) && oldUa.ValueKind != JsonValueKind.Null);
        Assert.True(fresh.TryGetProperty("ip", out var freshIp) && freshIp.ValueKind == JsonValueKind.String);
    }

    private sealed class FakeR2 : HttpMessageHandler
    {
        public List<(HttpMethod Method, string Path, string? Auth, string? Sha, long Length)> Calls { get; } = new();
        public HttpStatusCode Status { get; set; } = HttpStatusCode.OK;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct)
        {
            var body = r.Content is null ? [] : await r.Content.ReadAsByteArrayAsync(ct);
            Calls.Add((r.Method, r.RequestUri!.AbsoluteUri, r.Headers.Authorization?.ToString() ?? r.Headers.GetValues("Authorization").FirstOrDefault(), r.Headers.GetValues("x-amz-content-sha256").FirstOrDefault(), body.Length));
            return new HttpResponseMessage(Status) { Content = new StringContent(Status == HttpStatusCode.OK ? "" : "<Error>denied</Error>") };
        }
    }

    [Fact]
    public async Task File_storage_can_switch_to_cloudflare_r2_with_masked_secret_and_remote_delete()
    {
        var fake = new FakeR2();
        var app = App(b => b.ConfigureServices(s => s.AddHttpClient("blog-r2").ConfigurePrimaryHttpMessageHandler(() => fake)));
        var admin = await LoginAsync(app);
        static MultipartFormDataContent Form(string name, byte[] bytes) { var c = new MultipartFormDataContent(); c.Add(new ByteArrayContent(bytes), "file", name); return c; }

        // 預設本機；設定驗證
        Assert.Equal("local", (await J(await admin.GetAsync("/blogadmin/storage"))).GetProperty("data").GetProperty("provider").GetString());
        Assert.Equal(500, Code(await J(await admin.PutAsJsonAsync("/blogadmin/storage", new { provider = "nas" }))));
        Assert.Equal(500, Code(await J(await admin.PutAsJsonAsync("/blogadmin/storage", new { provider = "r2", r2AccountId = "acc" }))));           // 缺欄位
        Assert.Equal(500, Code(await J(await admin.PutAsJsonAsync("/blogadmin/storage", new { provider = "ftp", publicBaseUrl = "https://x.com", ftpHost = "h", ftpUser = "u", ftpPassword = "p", ftpDir = "/a/../b" }))));
        Assert.Equal(500, Code(await J(await admin.PutAsJsonAsync("/blogadmin/storage", new { provider = "r2", publicBaseUrl = "ftp://x", r2AccountId = "a", r2AccessKeyId = "k", r2SecretAccessKey = "s", r2Bucket = "b" }))));

        var cfg = new { provider = "r2", publicBaseUrl = "https://img.example.com/", r2AccountId = "acc123", r2AccessKeyId = "AKID", r2SecretAccessKey = "TOP-SECRET", r2Bucket = "my-bucket" };
        Assert.Equal(200, Code(await J(await admin.PostAsJsonAsync("/blogadmin/storage/test", cfg))));
        Assert.Contains(fake.Calls, c => c.Method == HttpMethod.Put && c.Path.StartsWith("https://acc123.r2.cloudflarestorage.com/my-bucket/blog/_test/"));
        Assert.Contains(fake.Calls, c => c.Method == HttpMethod.Delete);
        Assert.Equal(200, Code(await J(await admin.PutAsJsonAsync("/blogadmin/storage", cfg))));

        // 機密欄位回傳時遮蔽；用遮蔽值再儲存不會覆蓋原值
        var shown = (await J(await admin.GetAsync("/blogadmin/storage"))).GetProperty("data");
        Assert.Equal("******", shown.GetProperty("r2SecretAccessKey").GetString());
        Assert.DoesNotContain("TOP-SECRET", await admin.GetStringAsync("/blogadmin/storage"));
        Assert.Equal(200, Code(await J(await admin.PutAsJsonAsync("/blogadmin/storage", new { provider = "r2", publicBaseUrl = "https://img.example.com/", r2AccountId = "acc123", r2AccessKeyId = "AKID", r2SecretAccessKey = "******", r2Bucket = "my-bucket" }))));

        // 上傳：檔案送到 R2，網址是公開前綴 + 路徑，簽章標頭存在
        fake.Calls.Clear();
        var up = await J(await admin.PostAsync("/blogadmin/file/upload", Form("圖.png", new byte[] { 1, 2, 3 })));
        Assert.Equal(200, Code(up));
        var url = up.GetProperty("data").GetProperty("url").GetString()!;
        Assert.StartsWith("https://img.example.com/blog/", url);
        var put = Assert.Single(fake.Calls);
        Assert.Equal(HttpMethod.Put, put.Method); Assert.Equal(3, put.Length);
        Assert.StartsWith("AWS4-HMAC-SHA256 Credential=AKID/", put.Auth);
        Assert.EndsWith(url["https://img.example.com".Length..], put.Path);

        // 刪除：連 R2 上的檔案一起刪
        var fileId = (await J(await admin.GetAsync("/blogadmin/file/list"))).GetProperty("rows")[0].GetProperty("fileId").GetInt64();
        fake.Calls.Clear();
        Assert.Equal(200, Code(await J(await admin.DeleteAsync("/blogadmin/file/" + fileId))));
        Assert.Contains(fake.Calls, c => c.Method == HttpMethod.Delete && c.Path.EndsWith(url["https://img.example.com".Length..]));

        // R2 回拒絕：上傳失敗，且不留下紀錄
        fake.Status = HttpStatusCode.Forbidden;
        var denied = await J(await admin.PostAsync("/blogadmin/file/upload", Form("a.png", new byte[] { 1 })));
        Assert.Equal(500, Code(denied)); Assert.Contains("403", denied.GetProperty("msg").GetString());
        Assert.Equal(0, (await J(await admin.GetAsync("/blogadmin/file/list"))).GetProperty("total").GetInt32());

        // 切回本機後可正常上傳
        Assert.Equal(200, Code(await J(await admin.PutAsJsonAsync("/blogadmin/storage", new { provider = "local" }))));
        Assert.StartsWith("/profile/blog/", (await J(await admin.PostAsync("/blogadmin/file/upload", Form("b.png", new byte[] { 1 })))).GetProperty("data").GetProperty("url").GetString());
    }

    [Fact]
    public async Task Code_blocks_load_the_bundled_highlighter_only_when_needed()
    {
        var app = App();
        var admin = await LoginAsync(app);
        var web = app.CreateClient();
        var withCode = await NewArticle(admin, "有程式碼", "```csharp\nvar x = 1;\n```");
        var without = await NewArticle(admin, "沒程式碼", "只有文字");
        var page = await web.GetStringAsync($"/blog/default/post/{withCode}");
        Assert.Contains("/blog/assets/highlight.min.js", page); Assert.Contains("/blog/assets/hljs-light.css", page);
        Assert.Contains("class=\"copy\"", page.Replace("className='copy'", "class=\"copy\"").Replace("b.className='copy'", "class=\"copy\""));
        Assert.DoesNotContain("highlight.min.js", await web.GetStringAsync($"/blog/default/post/{without}"));

        var js = await web.GetAsync("/blog/assets/highlight.min.js");
        Assert.Equal(HttpStatusCode.OK, js.StatusCode);
        Assert.StartsWith("text/javascript", js.Content.Headers.ContentType!.ToString());
        Assert.True((await js.Content.ReadAsByteArrayAsync()).Length > 50_000);
        Assert.Equal(HttpStatusCode.OK, (await web.GetAsync("/blog/assets/hljs-light.css")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await web.GetAsync("/blog/assets/..%2fsecret.txt")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await web.GetAsync("/blog/assets/other.js")).StatusCode);
    }
}
