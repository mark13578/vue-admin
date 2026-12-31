using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MarkKe.Data;
using MarkKe.Framework.Extensions;

namespace MarkKe.Tests;

/// <summary>擴充模組：從資料夾載入 .dll、註冊服務與 API、補選單、權限、失敗時略過。</summary>
public class ExtensionTests : IClassFixture<ApiFactory>
{
    private readonly ApiFactory _f;
    public ExtensionTests(ApiFactory f) => _f = f;

    private static string SampleDir => Path.Combine(AppContext.BaseDirectory, "ext");
    private static async Task<JsonElement> J(HttpResponseMessage r) => await r.Content.ReadFromJsonAsync<JsonElement>();

    private WebApplicationFactory<Program> With(string? path, bool multi = false)
        => _f.WithWebHostBuilder(b =>
        {
            if (path is not null) b.UseSetting("Extensions:Path", path);
            if (multi) b.UseSetting("Tenant:Enabled", "true");
        });

    private static async Task<HttpClient> AdminAsync(WebApplicationFactory<Program> f)
    {
        await PolicyTestHelper.SetAsync(f.Services, p => p.CaptchaEnabled = false);
        var c = f.CreateClient();
        var j = await J(await c.PostAsJsonAsync("/login", new { username = "admin", password = "admin123", code = "", uuid = "" }));
        c.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", j.GetProperty("token").GetString());
        return c;
    }

    [Fact]
    public async Task Sample_module_is_loaded_from_the_folder_and_its_api_menu_and_permission_work()
    {
        Assert.True(File.Exists(Path.Combine(SampleDir, "MarkKe.Sample.Extension.dll")), "範例模組沒有被複製到 ext 資料夾");
        using var f = With(SampleDir);
        var admin = await AdminAsync(f);

        var hello = await J(await admin.GetAsync("/sample/hello"));
        Assert.Equal(200, hello.GetProperty("code").GetInt32());
        Assert.Contains("admin", hello.GetProperty("data").GetString());                // 模組註冊的服務有被注入

        // 清單：載入成功
        var list = (await J(await admin.GetAsync("/system/extension/list"))).GetProperty("data").EnumerateArray().ToList();
        Assert.Contains(list, e => e.GetProperty("name").GetString() == "範例模組" && e.GetProperty("loaded").GetBoolean());

        // 啟動時補了選單：目錄、頁面、掛在頁面下沒有按鈕；且重複啟動不會重複新增
        using (var scope = f.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<MarkKeDbContext>();
            Assert.Equal(1, await db.SysMenus.CountAsync(m => m.Perms == "sample:hello:list"));
            Assert.Equal(1, await db.SysMenus.CountAsync(m => m.Path == "sample" && m.MenuType == "M"));
            var ext = f.Services.GetRequiredService<IReadOnlyList<ExtensionInfo>>().Single(e => e.Name == "範例模組");
            using var again = f.Services.CreateScope();
            await ext.Instance!.InitializeAsync(again.ServiceProvider, CancellationToken.None);
            Assert.Equal(1, await db.SysMenus.CountAsync(m => m.Perms == "sample:hello:list"));
        }

        // 選單會出現在路由清單
        var routers = await admin.GetStringAsync("/getRouters");
        Assert.Contains("custom/sample/index", routers);

        // 沒有登入不能呼叫
        Assert.Equal(401, (await J(await f.CreateClient().GetAsync("/sample/hello"))).GetProperty("code").GetInt32());
    }

    [Fact]
    public async Task Without_the_folder_nothing_is_loaded_and_the_module_api_does_not_exist()
    {
        using var f = With(Path.Combine(AppContext.BaseDirectory, "no-such-extensions"));
        var admin = await AdminAsync(f);
        Assert.Empty(f.Services.GetRequiredService<IReadOnlyList<ExtensionInfo>>());
        Assert.Equal(404, (int)(await admin.GetAsync("/sample/hello")).StatusCode);
    }

    [Fact]
    public async Task A_broken_dll_is_skipped_and_reported_without_stopping_the_server()
    {
        var dir = Path.Combine(Path.GetTempPath(), "markke-ext-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            File.WriteAllText(Path.Combine(dir, "Broken.dll"), "這不是一個 .NET 組件");
            File.Copy(Path.Combine(SampleDir, "MarkKe.Sample.Extension.dll"), Path.Combine(dir, "MarkKe.Sample.Extension.dll"));
            using var f = With(dir);
            var admin = await AdminAsync(f);

            Assert.Equal(200, (await J(await admin.GetAsync("/sample/hello"))).GetProperty("code").GetInt32());   // 好的模組照常運作
            var list = (await J(await admin.GetAsync("/system/extension/list"))).GetProperty("data").EnumerateArray().ToList();
            var broken = list.Single(e => e.GetProperty("file").GetString() == "Broken.dll");
            Assert.False(broken.GetProperty("loaded").GetBoolean());
            Assert.False(string.IsNullOrEmpty(broken.GetProperty("error").GetString()));
        }
        finally { try { Directory.Delete(dir, true); } catch { /* 載入的 .dll 可能仍被鎖住，暫存檔留著無妨 */ } }
    }

    [Fact]
    public async Task Disabled_setting_skips_loading_even_if_the_folder_exists()
    {
        using var f = _f.WithWebHostBuilder(b => { b.UseSetting("Extensions:Path", SampleDir); b.UseSetting("Extensions:Enabled", "false"); });
        Assert.Empty(f.Services.GetRequiredService<IReadOnlyList<ExtensionInfo>>());
    }

    [Fact]
    public async Task Extension_menus_go_to_tenant_admins_but_the_list_stays_platform_only()
    {
        using var f = With(SampleDir, multi: true);
        var platform = await AdminAsync(f);
        var created = await J(await platform.PostAsJsonAsync("/system/tenant", new { tenantCode = "ext-co", tenantName = "擴充公司", adminUserName = "boss", adminPassword = "Boss12345" }));
        Assert.Equal(200, created.GetProperty("code").GetInt32());
        await PolicyTestHelper.SetAsync(f.Services, p => p.CaptchaEnabled = false, "ext-co");

        var c = f.CreateClient();
        var login = await J(await c.PostAsJsonAsync("/login", new { username = "boss", password = "Boss12345", code = "", uuid = "", tenantCode = "ext-co" }));
        c.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", login.GetProperty("token").GetString());

        Assert.Equal(200, (await J(await c.GetAsync("/sample/hello"))).GetProperty("code").GetInt32());     // 新租戶管理員拿得到模組權限
        Assert.NotEqual(200, (await J(await c.GetAsync("/system/extension/list"))).GetProperty("code").GetInt32());   // 清單是平台專用
    }
}
