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
}
