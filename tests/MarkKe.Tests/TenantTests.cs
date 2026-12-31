using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MarkKe.Common.Abstractions;
using MarkKe.Common.Utils;
using MarkKe.Data;
using MarkKe.Data.Entities;

namespace MarkKe.Tests;

/// <summary>多租戶：租戶代碼登入、資料隔離、寫入限制、舊資料庫升級。</summary>
public class TenantTests : IClassFixture<ApiFactory>, IDisposable
{
    private readonly ApiFactory _single;                          // 單租戶模式（預設）
    private readonly WebApplicationFactory<Program> _multi;       // 啟用多租戶（Tenant:Enabled=true）

    public TenantTests(ApiFactory factory)
    {
        _single = factory;
        _multi = factory.WithWebHostBuilder(b => b.UseSetting("Tenant:Enabled", "true"));
    }

    public void Dispose() => _multi.Dispose();

    private static async Task<JsonElement> J(HttpResponseMessage r) => await r.Content.ReadFromJsonAsync<JsonElement>();
    private static int Code(JsonElement j) => j.GetProperty("code").GetInt32();

    private static async Task DisableCaptchaAsync(IServiceProvider sp, string? tenantCode = null)
    {
        await PolicyTestHelper.SetAsync(sp, p => p.CaptchaEnabled = false);                 // 預設租戶（平台）
        if (!string.IsNullOrWhiteSpace(tenantCode)) await PolicyTestHelper.SetAsync(sp, p => p.CaptchaEnabled = false, tenantCode);
    }

    private static async Task<bool> TenantExistsAsync(IServiceProvider sp, string? code)
    {
        if (string.IsNullOrWhiteSpace(code)) return false;
        using var scope = sp.CreateScope();
        var c = code.Trim().ToLowerInvariant();
        return await scope.ServiceProvider.GetRequiredService<MarkKeDbContext>().SysTenants.AnyAsync(t => t.TenantCode == c);
    }

    private static async Task<JsonElement> LoginRawAsync(HttpClient c, string user, string pwd, string? tenantCode)
        => await J(await c.PostAsJsonAsync("/login", new { username = user, password = pwd, code = "", uuid = "", tenantCode }));

    private static async Task<HttpClient> LoginAsync(WebApplicationFactory<Program> f, string user, string pwd, string? tenantCode)
    {
        await DisableCaptchaAsync(f.Services, await TenantExistsAsync(f.Services, tenantCode) ? tenantCode : null);
        var client = f.CreateClient();
        var j = await LoginRawAsync(client, user, pwd, tenantCode);
        Assert.Equal(200, Code(j));
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", j.GetProperty("token").GetString());
        return client;
    }

    /// <summary>建立一個租戶，附一個部門、一個含指定權限的角色、一個名為 admin 的使用者。回傳租戶編號。</summary>
    private static async Task<long> CreateTenantAsync(IServiceProvider sp, string code, string status = "0",
        DateTime? expire = null, string password = "acme123", params string[] perms)
    {
        using var scope = sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<MarkKeDbContext>();

        // 同一個測試類別共用一個資料庫，同代碼已建立就直接沿用
        var existing = await db.SysTenants.FirstOrDefaultAsync(t => t.TenantCode == code);
        if (existing is not null) return existing.TenantId;

        var tenant = new SysTenant { TenantCode = code, TenantName = code, Status = status, ExpireTime = expire, CreateTime = DateTime.UtcNow };
        db.SysTenants.Add(tenant);
        await db.SaveChangesAsync();

        scope.ServiceProvider.GetRequiredService<TenantContext>().Use(tenant.TenantId);   // 之後的寫入都屬於這個租戶

        var dept = new SysDept { DeptName = code + " 公司", Ancestors = "0", ParentId = 0, Status = "0", DelFlag = "0", CreateTime = DateTime.UtcNow };
        var role = new SysRole { RoleName = "租戶管理員", RoleKey = "tenantadmin", RoleSort = 1, DataScope = "1", Status = "0", DelFlag = "0", CreateTime = DateTime.UtcNow };
        db.SysDepts.Add(dept);
        db.SysRoles.Add(role);
        await db.SaveChangesAsync();

        var menuIds = await db.SysMenus.Where(m => m.Perms != null && perms.Contains(m.Perms)).Select(m => m.MenuId).ToListAsync();
        foreach (var id in menuIds) db.SysRoleMenus.Add(new SysRoleMenu { RoleId = role.RoleId, MenuId = id });

        var user = new SysUser
        {
            UserName = "admin", NickName = code + " 管理員", DeptId = dept.DeptId, Password = SecurityUtils.HashPassword(password),
            Status = "0", DelFlag = "0", AuthSource = "local", CreateTime = DateTime.UtcNow
        };
        db.SysUsers.Add(user);
        await db.SaveChangesAsync();
        db.SysUserRoles.Add(new SysUserRole { UserId = user.UserId, RoleId = role.RoleId });
        await db.SaveChangesAsync();
        return tenant.TenantId;
    }

    // ------------------------------------------------------------------ 預設租戶與單租戶模式
    [Fact]
    public async Task Default_tenant_is_seeded_and_existing_data_belongs_to_it()
    {
        using var scope = _single.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<MarkKeDbContext>();

        var tenant = await db.SysTenants.SingleAsync(t => t.TenantId == TenantConstants.DefaultTenantId);
        Assert.Equal(TenantConstants.DefaultTenantCode, tenant.TenantCode);
        Assert.Equal("0", tenant.Status);

        // 種子資料（使用者 1、2 與部門 100–109）都歸預設租戶；其他測試可能已另外建立別的租戶的資料，所以不檢查「全部」
        var seededUsers = await db.SysUsers.IgnoreQueryFilters().Where(u => u.UserId <= 2).ToListAsync();
        Assert.Equal(2, seededUsers.Count);
        Assert.All(seededUsers, u => Assert.Equal(TenantConstants.DefaultTenantId, u.TenantId));
        var seededDepts = await db.SysDepts.IgnoreQueryFilters().Where(d => d.DeptId >= 100 && d.DeptId <= 109).ToListAsync();
        Assert.Equal(10, seededDepts.Count);
        Assert.All(seededDepts, d => Assert.Equal(TenantConstants.DefaultTenantId, d.TenantId));
    }

    [Fact]
    public async Task Single_tenant_mode_hides_the_tenant_field_and_ignores_any_tenant_code()
    {
        await DisableCaptchaAsync(_single.Services);
        var client = _single.CreateClient();

        var info = await J(await client.GetAsync("/captchaImage"));
        Assert.False(info.GetProperty("tenantEnabled").GetBoolean());

        var j = await LoginRawAsync(client, "admin", "admin123", "不存在的租戶");
        Assert.Equal(200, Code(j));    // 單租戶模式不看租戶代碼
    }

    // ------------------------------------------------------------------ 租戶代碼登入
    [Fact]
    public async Task Multi_tenant_login_resolves_the_tenant_code()
    {
        await DisableCaptchaAsync(_multi.Services);
        await CreateTenantAsync(_multi.Services, "ok-corp");
        await DisableCaptchaAsync(_multi.Services, "ok-corp");       // 新租戶的登入原則預設需要驗證碼
        var client = _multi.CreateClient();

        Assert.True((await J(await client.GetAsync("/captchaImage"))).GetProperty("tenantEnabled").GetBoolean());

        Assert.Equal(200, Code(await LoginRawAsync(client, "admin", "admin123", null)));          // 空白 → 預設租戶
        Assert.Equal(200, Code(await LoginRawAsync(client, "admin", "admin123", "DEFAULT")));     // 不分大小寫
        Assert.Equal(200, Code(await LoginRawAsync(client, "admin", "acme123", "OK-Corp")));      // 另一個租戶，同名帳號、不同密碼

        // 租戶決定帳號：預設租戶的密碼不能登入另一個租戶
        Assert.NotEqual(200, Code(await LoginRawAsync(client, "admin", "admin123", "ok-corp")));
    }

    [Theory]
    [InlineData("不存在")]
    [InlineData("disabled-corp")]
    [InlineData("expired-corp")]
    public async Task Unknown_disabled_or_expired_tenant_cannot_login_and_gets_the_same_message(string tenantCode)
    {
        await DisableCaptchaAsync(_multi.Services);
        await CreateTenantAsync(_multi.Services, "disabled-corp", status: "1");
        await CreateTenantAsync(_multi.Services, "expired-corp", expire: DateTime.UtcNow.AddDays(-1));
        var client = _multi.CreateClient();

        var j = await LoginRawAsync(client, "admin", "acme123", tenantCode);
        Assert.NotEqual(200, Code(j));
        Assert.Equal("租戶代碼不存在、已停用或已到期", j.GetProperty("msg").GetString());
    }

    // ------------------------------------------------------------------ 資料隔離
    [Fact]
    public async Task Tenants_only_see_their_own_data()
    {
        var acmeId = await CreateTenantAsync(_multi.Services, "iso-corp", perms: ["system:user:list", "system:dept:list", "monitor:logininfor:list"]);
        var acme = await LoginAsync(_multi, "admin", "acme123", "iso-corp");
        var main = await LoginAsync(_multi, "admin", "admin123", null);

        var acmeUsers = await J(await acme.GetAsync("/system/user/list"));
        Assert.Equal(1, acmeUsers.GetProperty("total").GetInt32());
        Assert.Equal("iso-corp 管理員", acmeUsers.GetProperty("rows")[0].GetProperty("nickName").GetString());

        var mainUsers = await J(await main.GetAsync("/system/user/list"));
        Assert.Equal(2, mainUsers.GetProperty("total").GetInt32());      // 種子的 admin、ry；看不到 iso-corp 的
        Assert.DoesNotContain(mainUsers.GetProperty("rows").EnumerateArray(), u => u.GetProperty("nickName").GetString()!.StartsWith("iso-corp"));

        var acmeDepts = await J(await acme.GetAsync("/system/dept/list"));
        Assert.Equal(1, acmeDepts.GetProperty("data").GetArrayLength());

        // 登入紀錄也歸屬於各自的租戶
        using var scope = _multi.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<MarkKeDbContext>();
        Assert.True(await db.SysLogininfors.IgnoreQueryFilters().AnyAsync(l => l.TenantId == acmeId && l.Status == "0"));
        var acmeLogs = await J(await acme.GetAsync("/monitor/logininfor/list"));
        Assert.All(acmeLogs.GetProperty("rows").EnumerateArray(), l => Assert.Equal("admin", l.GetProperty("userName").GetString()));
        Assert.Equal(acmeLogs.GetProperty("total").GetInt32(),
            await db.SysLogininfors.IgnoreQueryFilters().CountAsync(l => l.TenantId == acmeId));
    }

    [Fact]
    public async Task Writes_default_to_the_current_tenant_and_cannot_target_another_tenant()
    {
        var acmeId = await CreateTenantAsync(_multi.Services, "write-corp");

        using var scope = _multi.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<MarkKeDbContext>();   // 目前租戶＝預設租戶

        var post = new SysPost { PostCode = "t-post", PostName = "測試職位", PostSort = 9, Status = "0", CreateTime = DateTime.UtcNow };
        db.SysPosts.Add(post);
        await db.SaveChangesAsync();
        Assert.Equal(TenantConstants.DefaultTenantId, post.TenantId);          // 自動填入

        db.SysPosts.Add(new SysPost { PostCode = "evil", PostName = "跨租戶", PostSort = 9, Status = "0", TenantId = acmeId });
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
        Assert.Contains("不可寫入其他租戶", ex.Message);
        db.ChangeTracker.Clear();

        var tracked = await db.SysPosts.SingleAsync(p => p.PostCode == "t-post");
        tracked.TenantId = acmeId;                                             // 想把資料搬去別的租戶
        var ex2 = await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
        Assert.Contains("不可變更資料所屬的租戶", ex2.Message);
    }

    [Fact]
    public async Task Online_users_and_force_logout_are_scoped_to_the_tenant()
    {
        await CreateTenantAsync(_multi.Services, "online-corp", perms: ["system:user:list", "monitor:online:list", "monitor:online:forceLogout"]);
        var acme = await LoginAsync(_multi, "admin", "acme123", "online-corp");
        var main = await LoginAsync(_multi, "admin", "admin123", null);

        var acmeOnline = await J(await acme.GetAsync("/monitor/online/list"));
        Assert.Equal(1, acmeOnline.GetProperty("total").GetInt32());
        var acmeTokenId = acmeOnline.GetProperty("rows")[0].GetProperty("tokenId").GetString();

        var mainOnline = await J(await main.GetAsync("/monitor/online/list"));
        Assert.DoesNotContain(mainOnline.GetProperty("rows").EnumerateArray(), r => r.GetProperty("tokenId").GetString() == acmeTokenId);

        // 預設租戶的管理員（擁有全部權限）也不能踢掉別的租戶的人
        await main.DeleteAsync($"/monitor/online/{acmeTokenId}");
        Assert.Equal(200, Code(await J(await acme.GetAsync("/system/user/list"))));
    }

    [Fact]
    public async Task Disabling_a_tenant_invalidates_its_existing_sessions()
    {
        var id = await CreateTenantAsync(_multi.Services, "kick-corp", perms: ["system:user:list"]);
        var acme = await LoginAsync(_multi, "admin", "acme123", "kick-corp");
        Assert.Equal(200, Code(await J(await acme.GetAsync("/system/user/list"))));

        using (var scope = _multi.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<MarkKeDbContext>();
            await db.SysTenants.Where(t => t.TenantId == id).ExecuteUpdateAsync(s => s.SetProperty(t => t.Status, "1"));
            await scope.ServiceProvider.GetRequiredService<ICacheService>().RemoveAsync("tenant_info:" + id);   // 租戶資訊快取（正式環境最長 1 分鐘）
        }

        Assert.Equal(401, Code(await J(await acme.GetAsync("/system/user/list"))));
    }

    // ------------------------------------------------------------------ 舊資料庫升級
    [Fact]
    public async Task Legacy_database_without_tenant_columns_is_upgraded_and_keeps_its_data()
    {
        using var target = TestDatabase.Create();
        {
            var options = target.Options();

            await using (var db = new MarkKeDbContext(options))
            {
                await DatabaseSeeder.InitializeAsync(db);

                // 還原成「升級前」的樣子：拿掉租戶欄位、索引與租戶資料表
#pragma warning disable EF1002 // 資料表名稱來自程式內的常數清單，不是外部輸入
                foreach (var table in MarkKeDbContext.TenantScopedTables.Where(t => t != "sys_login_policy"))
                {
                    await db.Database.ExecuteSqlRawAsync(TestDatabase.DropIndexSql(MarkKeDbContext.TenantIndexName(table), table));
                    await db.Database.ExecuteSqlRawAsync($"ALTER TABLE {TestDatabase.Q(table)} DROP COLUMN {TestDatabase.Q("tenant_id")}");
                }
                await db.Database.ExecuteSqlRawAsync($"DROP TABLE {TestDatabase.Q("sys_tenant")}");
                await db.Database.ExecuteSqlRawAsync($"DROP TABLE {TestDatabase.Q("sys_login_policy")}");      // 舊版沒有登入原則表
#pragma warning restore EF1002
                await db.Database.ExecuteSqlRawAsync("ALTER TABLE sys_job DROP COLUMN tenant_id");

                // 舊版沒有「租戶管理」選單（編號 119、1100–1104）
                await db.Database.ExecuteSqlRawAsync("DELETE FROM sys_role_menu WHERE menu_id = 119 OR menu_id BETWEEN 1100 AND 1104");
                await db.Database.ExecuteSqlRawAsync("DELETE FROM sys_menu WHERE menu_id = 119 OR menu_id BETWEEN 1100 AND 1104");
                await db.Database.ExecuteSqlRawAsync("DELETE FROM sys_role_menu WHERE menu_id = 120 OR menu_id BETWEEN 1110 AND 1111");
                await db.Database.ExecuteSqlRawAsync("DELETE FROM sys_menu WHERE menu_id = 120 OR menu_id BETWEEN 1110 AND 1111");

                // 舊版把驗證碼、註冊、密碼規則放在「參數設定」
                db.SysConfigs.AddRange(
                    new SysConfig { ConfigName = "驗證碼", ConfigKey = "sys.account.captchaEnabled", ConfigValue = "false", ConfigType = "Y" },
                    new SysConfig { ConfigName = "註冊", ConfigKey = "sys.account.registerUser", ConfigValue = "true", ConfigType = "Y" },
                    new SysConfig { ConfigName = "字元", ConfigKey = "sys.account.chrtype", ConfigValue = "3", ConfigType = "Y" },
                    new SysConfig { ConfigName = "週期", ConfigKey = "sys.account.passwordValidateDays", ConfigValue = "90", ConfigType = "Y" });
                await db.SaveChangesAsync();
            }

            // 一般啟動流程：這時資料庫是舊結構，升級後資料不能少
            await using (var db = new MarkKeDbContext(options))
            {
                await DatabaseSeeder.InitializeAsync(db);

                Assert.Equal(2, await db.SysUsers.CountAsync());
                Assert.Equal(10, await db.SysDepts.CountAsync());
                Assert.True(await db.SysUsers.IgnoreQueryFilters().AllAsync(u => u.TenantId == TenantConstants.DefaultTenantId));
                Assert.Equal(TenantConstants.DefaultTenantCode, (await db.SysTenants.SingleAsync()).TenantCode);
                Assert.NotNull(await db.SysUsers.SingleAsync(u => u.UserName == "admin"));

                // 排程工作補上「執行租戶」欄位，既有工作歸入預設租戶
                Assert.Equal(3, await db.SysJobs.CountAsync(j => j.TenantId == TenantConstants.DefaultTenantId));

                // 登入原則：補上資料表與選單，舊的「參數設定」值搬進預設租戶的登入原則，舊參數移除
                var policy = LoginPolicy.FromJson((await db.SysLoginPolicies.SingleAsync()).PolicyJson);
                Assert.False(policy.CaptchaEnabled);
                Assert.True(policy.RegisterEnabled);
                Assert.True(policy.RequireLetter && policy.RequireDigit && !policy.RequireSpecial);
                Assert.Equal(90, policy.PasswordValidDays);
                Assert.False(await db.SysConfigs.AnyAsync(c => c.ConfigKey.StartsWith("sys.account.")));
                Assert.Equal(3, await db.SysMenus.CountAsync(m => m.MenuId == 120 || (m.MenuId >= 1110 && m.MenuId <= 1111)));

                // 升級時補上「租戶管理」選單與按鈕，原本能看伺服器監控（平台層級）的角色一併取得
                Assert.Equal(6, await db.SysMenus.CountAsync(m => m.MenuId == 119 || (m.MenuId >= 1100 && m.MenuId <= 1104)));
                Assert.Equal(6, await db.SysRoleMenus.CountAsync(rm => rm.RoleId == 2 && (rm.MenuId == 119 || (rm.MenuId >= 1100 && rm.MenuId <= 1104))));
            }

            // 再跑一次不會出錯，也不會重複建立租戶或選單
            await using (var db = new MarkKeDbContext(options))
            {
                await DatabaseSeeder.InitializeAsync(db);
                Assert.Equal(1, await db.SysTenants.CountAsync());
                Assert.Equal(1, await db.SysLoginPolicies.CountAsync());
                Assert.Equal(6, await db.SysMenus.CountAsync(m => m.MenuId == 119 || (m.MenuId >= 1100 && m.MenuId <= 1104)));
            }
        }
    }
}
