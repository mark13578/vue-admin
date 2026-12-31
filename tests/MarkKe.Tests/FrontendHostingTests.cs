using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace MarkKe.Tests;

/// <summary>安裝包把前端放在 wwwroot 由後端一併提供：同一個連接埠、前端以 /prod-api 呼叫 API。</summary>
public class FrontendHostingTests : IClassFixture<ApiFactory>, IDisposable
{
    private readonly string _webRoot = Path.Combine(Path.GetTempPath(), $"markke-www-{Guid.NewGuid():N}");
    private readonly WebApplicationFactory<Program> _withUi;
    private readonly ApiFactory _noUi;

    public FrontendHostingTests(ApiFactory factory)
    {
        Directory.CreateDirectory(Path.Combine(_webRoot, "assets"));
        File.WriteAllText(Path.Combine(_webRoot, "index.html"), "<html><body>MarkKe-UI</body></html>");
        File.WriteAllText(Path.Combine(_webRoot, "assets", "app.js"), "console.log('app')");
        _noUi = factory;
        _withUi = factory.WithWebHostBuilder(b => b.UseWebRoot(_webRoot));
    }

    public void Dispose()
    {
        _withUi.Dispose();
        try { Directory.Delete(_webRoot, true); } catch { /* 忽略暫存檔清理失敗 */ }
    }

    [Fact]
    public async Task Root_and_static_assets_are_served()
    {
        var c = _withUi.CreateClient();
        Assert.Contains("MarkKe-UI", await c.GetStringAsync("/"));
        Assert.Contains("console.log", await c.GetStringAsync("/assets/app.js"));
    }

    [Fact]
    public async Task Frontend_routes_fall_back_to_index_html_so_refresh_works()
    {
        var c = _withUi.CreateClient();
        var r = await c.GetAsync("/system/user");                    // 前端路由，不是檔案
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Contains("MarkKe-UI", await r.Content.ReadAsStringAsync());
        Assert.Equal("text/html", r.Content.Headers.ContentType!.MediaType);
    }

    [Fact]
    public async Task Api_is_only_reachable_under_the_prod_api_prefix_except_health_and_swagger()
    {
        var c = _withUi.CreateClient();
        var j = await c.GetFromJsonAsync<JsonElement>("/prod-api/captchaImage");
        Assert.Equal(200, j.GetProperty("code").GetInt32());

        // 沒有前綴的路徑交給前端（與 API 路由撞名的 /system/user 也是），不會誤打到 API
        var page = await c.GetAsync("/system/user");
        Assert.Contains("MarkKe-UI", await page.Content.ReadAsStringAsync());
        Assert.Contains("MarkKe-UI", await c.GetStringAsync("/captchaImage"));

        // 負載平衡器探測與 swagger 維持原路徑
        Assert.Equal(HttpStatusCode.OK, (await c.GetAsync("/health")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await c.GetAsync("/prod-api/health")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await c.GetAsync("/swagger/v1/swagger.json")).StatusCode);
    }

    [Fact]
    public async Task Unknown_api_paths_and_missing_files_stay_404_instead_of_returning_the_page()
    {
        var c = _withUi.CreateClient();
        Assert.Equal(HttpStatusCode.NotFound, (await c.GetAsync("/prod-api/no/such/api")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await c.GetAsync("/assets/missing.js")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await c.PostAsync("/system/user", null)).StatusCode);   // 非 GET 的未前綴請求不是前端頁面
    }

    [Fact]
    public async Task Without_a_frontend_nothing_changes()
    {
        var c = _noUi.CreateClient();                                  // 沒有 wwwroot/index.html：開發與一般測試的情況
        Assert.Equal(HttpStatusCode.NotFound, (await c.GetAsync("/")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await c.GetAsync("/prod-api/captchaImage")).StatusCode);   // 不啟用 /prod-api 前綴
        Assert.Equal(200, (await c.GetFromJsonAsync<JsonElement>("/captchaImage")).GetProperty("code").GetInt32());
    }
}

/// <summary>網站標題（Site:Title）：公開端點，沒設定時回空值。</summary>
public class SiteConfigTests : IClassFixture<ApiFactory>
{
    private readonly ApiFactory _f;
    public SiteConfigTests(ApiFactory f) => _f = f;

    [Fact]
    public async Task Site_title_is_empty_by_default_and_follows_the_setting_without_login()
    {
        var plain = await _f.CreateClient().GetFromJsonAsync<JsonElement>("/siteConfig");
        Assert.Equal(200, plain.GetProperty("code").GetInt32());
        Assert.Equal(JsonValueKind.Null, plain.GetProperty("title").ValueKind);

        using var custom = _f.WithWebHostBuilder(b => b.UseSetting("Site:Title", "  我的公司後台 "));
        var j = await custom.CreateClient().GetFromJsonAsync<JsonElement>("/siteConfig");
        Assert.Equal("我的公司後台", j.GetProperty("title").GetString());
    }
}
