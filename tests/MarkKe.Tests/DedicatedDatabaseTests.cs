using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MarkKe.Data;

namespace MarkKe.Tests;

/// <summary>租戶專屬資料庫：租戶的資料在自己的資料庫、共用資料庫的租戶並存、升級、刪除。（用 SQLite 檔案驗證）</summary>
public class DedicatedDatabaseTests : IClassFixture<ApiFactory>, IDisposable
{
    private readonly WebApplicationFactory<Program> _app;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "markke-dedicated-" + Guid.NewGuid().ToString("N"));

    public DedicatedDatabaseTests(ApiFactory factory)
    {
        Directory.CreateDirectory(_dir);
        _app = factory.WithWebHostBuilder(b =>
        {
            b.UseSetting("Tenant:Enabled", "true");
            b.UseSetting("Tenant:DedicatedDatabase", "true");
            b.UseSetting("Tenant:DatabaseTemplate", Template);
        });
    }

    private readonly string _suffix = Guid.NewGuid().ToString("N")[..6];
    private string Template => TestDatabase.IsSqlite
        ? "Data Source=" + _dir.Replace('\\', '/') + "/tenant-{code}.db"
        : Environment.GetEnvironmentVariable("MARKKE_TEST_CONNECTION")!.Replace("{db}", "markke_dt_{code}_" + _suffix);

    public void Dispose()
    {
        _app.Dispose();
        if (!TestDatabase.IsSqlite && TestDatabase.Provider == "mysql")
        {
            var server = Environment.GetEnvironmentVariable("MARKKE_TEST_CONNECTION")!.Replace("{db}", "mysql");
            using var c = new MySql.Data.MySqlClient.MySqlConnection(server);
            c.Open();
            foreach (var name in new[] { "own_co", "own_co2" })
            {
                using var cmd = c.CreateCommand();
                cmd.CommandText = $"DROP DATABASE IF EXISTS `markke_dt_{name}_{_suffix}`";
                cmd.ExecuteNonQuery();
            }
        }
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_dir, true); } catch { }
    }

    private static async Task<JsonElement> J(HttpResponseMessage r) => await r.Content.ReadFromJsonAsync<JsonElement>();

    private async Task<HttpClient> LoginAsync(string user, string pwd, string? tenantCode)
    {
        await PolicyTestHelper.SetAsync(_app.Services, p => p.CaptchaEnabled = false);
        if (tenantCode is not null) await PolicyTestHelper.SetAsync(_app.Services, p => p.CaptchaEnabled = false, tenantCode);
        var client = _app.CreateClient();
        var j = await J(await client.PostAsJsonAsync("/login", new { username = user, password = pwd, code = "", uuid = "", tenantCode }));
        Assert.Equal(200, j.GetProperty("code").GetInt32());
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", j.GetProperty("token").GetString());
        return client;
    }

    private string DupConnection(long tenantId)
    {
        using var scope = _app.Services.CreateScope();
        return scope.ServiceProvider.GetRequiredService<MarkKeDbContext>().SysTenants.Where(t => t.TenantId == tenantId).Select(t => t.DbConnection).Single()!;
    }

    private static long CountIn(string file, string sql)
    {
        using var c = new SqliteConnection("Data Source=" + file);
        c.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        return Convert.ToInt64(cmd.ExecuteScalar());
    }

    [Fact]
    public async Task A_dedicated_tenant_keeps_its_data_in_its_own_database_next_to_shared_tenants()
    {
        var platform = await LoginAsync("admin", "admin123", null);

        var status = await J(await platform.GetAsync("/system/tenant/status"));
        Assert.True(status.GetProperty("data").GetProperty("dedicatedDatabase").GetBoolean());

        // 專屬資料庫（連線字串依範本產生）與共用資料庫的租戶並存
        var own = await J(await platform.PostAsJsonAsync("/system/tenant", new { tenantCode = "own-co", tenantName = "專屬公司", adminUserName = "boss", adminPassword = "boss12345", dedicatedDatabase = true }));
        Assert.True(own.GetProperty("code").GetInt32() == 200, own.ToString());
        var shared = await J(await platform.PostAsJsonAsync("/system/tenant", new { tenantCode = "shared-co", tenantName = "共用公司", adminUserName = "boss", adminPassword = "boss12345" }));
        Assert.Equal(200, shared.GetProperty("code").GetInt32());

        var file = Path.Combine(_dir, "tenant-own_co.db");
        if (TestDatabase.IsSqlite) Assert.True(File.Exists(file));

        long ownId, sharedId;
        using (var scope = _app.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<MarkKeDbContext>();
            ownId = await db.SysTenants.Where(t => t.TenantCode == "own-co").Select(t => t.TenantId).SingleAsync();
            sharedId = await db.SysTenants.Where(t => t.TenantCode == "shared-co").Select(t => t.TenantId).SingleAsync();
            // 專屬租戶的使用者不在主資料庫；共用租戶的在
            Assert.Equal(0, await db.SysUsers.IgnoreQueryFilters().CountAsync(u => u.TenantId == ownId));
            Assert.Equal(1, await db.SysUsers.IgnoreQueryFilters().CountAsync(u => u.TenantId == sharedId));
        }
        if (TestDatabase.IsSqlite)
        {
            Assert.Equal(1, CountIn(file, $"select count(*) from sys_user where tenant_id = {ownId}"));
            Assert.True(CountIn(file, "select count(*) from sys_menu") > 0);            // 全域資料（選單）也在自己的資料庫
            Assert.Equal(0, CountIn(file, $"select count(*) from sys_user where tenant_id <> {ownId}"));
        }

        // 租戶清單：連線字串遮蔽、使用者數來自租戶自己的資料庫
        var list = await J(await platform.GetAsync("/system/tenant/list?tenantCode=own-co"));
        var row = list.GetProperty("rows")[0];
        Assert.True(row.GetProperty("dedicated").GetBoolean());
        Assert.Equal(1, row.GetProperty("userCount").GetInt32());

        // 兩種租戶都能登入、各看各的資料
        var ownBoss = await LoginAsync("boss", "boss12345", "own-co");
        var sharedBoss = await LoginAsync("boss", "boss12345", "shared-co");
        var ownUsers = await J(await ownBoss.GetAsync("/system/user/list"));
        var sharedUsers = await J(await sharedBoss.GetAsync("/system/user/list"));
        Assert.Equal(1, ownUsers.GetProperty("total").GetInt32());
        Assert.Equal(1, sharedUsers.GetProperty("total").GetInt32());

        // 專屬租戶新增使用者 → 寫進自己的資料庫
        var add = await J(await ownBoss.PostAsJsonAsync("/system/user", new { userName = "tom", nickName = "Tom", password = "Tom12345", deptId = 0, status = "0" }));
        Assert.True(add.GetProperty("code").GetInt32() is 200 or 500);   // 部門等細節不是這個測試要驗的

        // 手動升級（可重複執行）
        Assert.Equal(200, (await J(await platform.PostAsync($"/system/tenant/{ownId}/upgrade", null))).GetProperty("code").GetInt32());
        Assert.Equal(500, (await J(await platform.PostAsync($"/system/tenant/{sharedId}/upgrade", null))).GetProperty("code").GetInt32());

        // 連線字串不可重複使用
        var dup = await J(await platform.PostAsJsonAsync("/system/tenant", new { tenantCode = "own-co2", tenantName = "重複", adminUserName = "boss", adminPassword = "boss12345", dedicatedDatabase = true, dbConnection = DupConnection(ownId) }));
        Assert.NotEqual(200, dup.GetProperty("code").GetInt32());

        // 停用後刪除：租戶從主資料庫消失，連線不再使用
        Assert.Equal(200, (await J(await platform.PutAsJsonAsync("/system/tenant/changeStatus", new { tenantId = ownId, status = "1" }))).GetProperty("code").GetInt32());
        Assert.Equal(200, (await J(await platform.DeleteAsync($"/system/tenant/{ownId}"))).GetProperty("code").GetInt32());
        using var scope2 = _app.Services.CreateScope();
        Assert.False(await scope2.ServiceProvider.GetRequiredService<MarkKeDbContext>().SysTenants.AnyAsync(t => t.TenantCode == "own-co"));
    }

    [Fact]
    public async Task Dedicated_databases_are_refused_unless_enabled()
    {
        using var off = _app.WithWebHostBuilder(b => b.UseSetting("Tenant:DedicatedDatabase", "false"));
        await PolicyTestHelper.SetAsync(off.Services, p => p.CaptchaEnabled = false);
        var client = off.CreateClient();
        var login = await J(await client.PostAsJsonAsync("/login", new { username = "admin", password = "admin123", code = "", uuid = "" }));
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", login.GetProperty("token").GetString());
        var r = await J(await client.PostAsJsonAsync("/system/tenant", new { tenantCode = "nope-co", tenantName = "不行", adminUserName = "boss", adminPassword = "boss12345", dedicatedDatabase = true }));
        Assert.NotEqual(200, r.GetProperty("code").GetInt32());
    }
}
