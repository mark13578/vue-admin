using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MarkKe.Common.Abstractions;
using MarkKe.Data;

namespace MarkKe.Tests;

/// <summary>租戶管理：建立租戶（含管理員）、平台層級權限限制、停用／刪除、重設密碼、日誌不含密碼。</summary>
public class TenantManagementTests : IClassFixture<ApiFactory>, IDisposable
{
    private readonly WebApplicationFactory<Program> _multi;
    private readonly ApiFactory _single;

    public TenantManagementTests(ApiFactory factory)
    {
        _single = factory;
        _multi = factory.WithWebHostBuilder(b => b.UseSetting("Tenant:Enabled", "true"));
    }

    public void Dispose() => _multi.Dispose();

    private static async Task<JsonElement> J(HttpResponseMessage r) => await r.Content.ReadFromJsonAsync<JsonElement>();
    private static int Code(JsonElement j) => j.GetProperty("code").GetInt32();

    private async Task<HttpClient> LoginAsync(string user, string pwd, string? tenantCode)
    {
        await PolicyTestHelper.SetAsync(_multi.Services, p => p.CaptchaEnabled = false);      // 預設租戶（平台）
        if (!string.IsNullOrWhiteSpace(tenantCode))
        {
            using var scope = _multi.Services.CreateScope();
            var code = tenantCode.Trim().ToLowerInvariant();
            if (await scope.ServiceProvider.GetRequiredService<MarkKeDbContext>().SysTenants.AnyAsync(t => t.TenantCode == code))
                await PolicyTestHelper.SetAsync(_multi.Services, p => p.CaptchaEnabled = false, tenantCode);
        }
        var client = _multi.CreateClient();
        var j = await J(await client.PostAsJsonAsync("/login", new { username = user, password = pwd, code = "", uuid = "", tenantCode }));
        Assert.Equal(200, Code(j));
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", j.GetProperty("token").GetString());
        return client;
    }

    private async Task<JsonElement> LoginRawAsync(string user, string pwd, string? tenantCode)
        => await J(await _multi.CreateClient().PostAsJsonAsync("/login", new { username = user, password = pwd, code = "", uuid = "", tenantCode }));

    private static object NewTenant(string code, string name = "測試公司", string admin = "boss", string pwd = "boss12345", DateTime? expire = null)
        => new { tenantCode = code, tenantName = name, adminUserName = admin, adminPassword = pwd, expireTime = expire, remark = "測試" };

    private async Task<(HttpClient platform, long tenantId)> CreateAsync(string code, string pwd = "boss12345")
    {
        var platform = await LoginAsync("admin", "admin123", null);
        var j = await J(await platform.PostAsJsonAsync("/system/tenant", NewTenant(code, code + " 公司", "boss", pwd)));
        Assert.Equal(200, Code(j));
        await PolicyTestHelper.SetAsync(_multi.Services, p => p.CaptchaEnabled = false, code);   // 新租戶的登入原則預設需要驗證碼
        using var scope = _multi.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<MarkKeDbContext>();
        return (platform, (await db.SysTenants.SingleAsync(t => t.TenantCode == code)).TenantId);
    }

    // ------------------------------------------------------------------ 建立
    [Fact]
    public async Task Creating_a_tenant_also_creates_its_company_dept_admin_role_and_first_admin()
    {
        var (platform, id) = await CreateAsync("new-co");

        var list = await J(await platform.GetAsync("/system/tenant/list?tenantCode=new-co"));
        Assert.Equal(1, list.GetProperty("total").GetInt32());
        var row = list.GetProperty("rows")[0];
        Assert.Equal(1, row.GetProperty("userCount").GetInt32());
        Assert.False(row.GetProperty("isDefault").GetBoolean());

        // 新租戶的第一位管理員能直接登入，只看得到自己租戶的資料
        var boss = await LoginAsync("boss", "boss12345", "NEW-CO");
        var users = await J(await boss.GetAsync("/system/user/list"));
        Assert.Equal(1, users.GetProperty("total").GetInt32());
        var depts = await J(await boss.GetAsync("/system/dept/list"));
        Assert.Equal("new-co 公司", depts.GetProperty("data")[0].GetProperty("deptName").GetString());

        // 他的租戶層級選單都在（使用者、角色、部門、職位、公告、日誌、線上使用者）
        var routers = (await boss.GetStringAsync("/getRouters"));
        foreach (var path in new[] { "user", "role", "dept", "post", "notice", "operlog", "logininfor", "online" })
            Assert.Contains($"\"path\":\"{path}\"", routers);
        Assert.Equal(id, (await J(await boss.GetAsync("/getInfo"))).GetProperty("user").GetProperty("tenantId").GetInt64());
    }

    [Theory]
    [InlineData("A", "租戶代碼須為")]                 // 太短且含大寫
    [InlineData("bad code", "租戶代碼須為")]
    [InlineData("-bad", "租戶代碼須為")]
    [InlineData("default", "已存在")]                 // 預設租戶的代碼
    public async Task Tenant_code_is_validated_and_unique(string code, string expectedMessage)
    {
        var platform = await LoginAsync("admin", "admin123", null);
        var j = await J(await platform.PostAsJsonAsync("/system/tenant", NewTenant(code)));
        Assert.NotEqual(200, Code(j));
        Assert.Contains(expectedMessage, j.GetProperty("msg").GetString());
    }

    [Fact]
    public async Task Creating_requires_a_valid_admin_and_a_future_expiry_and_does_not_leave_partial_data()
    {
        var platform = await LoginAsync("admin", "admin123", null);

        Assert.Contains("密碼長度", (await J(await platform.PostAsJsonAsync("/system/tenant", NewTenant("weak-co", pwd: "1")))).GetProperty("msg").GetString());
        Assert.Contains("帳號長度", (await J(await platform.PostAsJsonAsync("/system/tenant", NewTenant("weak-co", admin: "x")))).GetProperty("msg").GetString());
        Assert.Contains("到期時間必須晚於現在",
            (await J(await platform.PostAsJsonAsync("/system/tenant", NewTenant("weak-co", expire: DateTime.Now.AddDays(-1))))).GetProperty("msg").GetString());

        using var scope = _multi.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<MarkKeDbContext>();
        Assert.False(await db.SysTenants.AnyAsync(t => t.TenantCode == "weak-co"));   // 驗證失敗不會留下半套資料
    }

    [Fact]
    public async Task Times_are_returned_as_utc_so_the_browser_can_show_local_time()
    {
        var platform = await LoginAsync("admin", "admin123", null);
        var row = (await J(await platform.GetAsync("/system/tenant/list"))).GetProperty("rows")[0];
        Assert.EndsWith("Z", row.GetProperty("createTime").GetString());     // 例如 2026-12-29T03:07:49.5711339Z

        var post = (await J(await platform.GetAsync("/system/post/list"))).GetProperty("rows")[0];
        Assert.EndsWith("Z", post.GetProperty("createTime").GetString());
    }

    // ------------------------------------------------------------------ 平台層級的限制
    [Fact]
    public async Task Tenant_admins_cannot_reach_platform_features_even_if_granted_the_menus_directly()
    {
        var (_, tenantId) = await CreateAsync("limit-co");
        var boss = await LoginAsync("boss", "boss12345", "limit-co");

        // 沒有平台層級權限
        Assert.Equal(403, Code(await J(await boss.GetAsync("/system/tenant/list"))));
        Assert.Equal(403, Code(await J(await boss.GetAsync("/system/config/list"))));

        // 選單與角色表單都看不到平台層級的選單
        var routers = await boss.GetStringAsync("/getRouters");
        foreach (var path in new[] { "tenant", "config", "dict", "job", "server", "cache", "health", "build", "gen", "swagger", "tool" })
            Assert.DoesNotContain($"\"path\":\"{path}\"", routers);

        // 直接呼叫 API，替自己的角色加上平台層級選單（租戶管理、參數設定、系統介面…）
        var roles = await J(await boss.GetAsync("/system/role/list"));
        var role = roles.GetProperty("rows")[0];
        long[] platformMenuIds;
        using (var scope = _multi.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<MarkKeDbContext>();
            platformMenuIds = await db.SysMenus
                .Where(m => m.Perms!.StartsWith("system:tenant:") || m.Perms.StartsWith("system:config:") || m.Perms.StartsWith("tool:"))
                .Select(m => m.MenuId).ToArrayAsync();
        }
        Assert.NotEmpty(platformMenuIds);
        var edit = await J(await boss.PutAsJsonAsync("/system/role", new
        {
            roleId = role.GetProperty("roleId").GetInt64(), roleName = "租戶管理員", roleKey = "tenantadmin", roleSort = 1,
            status = "0", dataScope = "1", menuIds = platformMenuIds
        }));
        Assert.Equal(200, Code(edit));   // 寫入本身不會被擋，但沒有效果

        // 重新登入（權限在登入時決定）後，仍然沒有平台層級權限
        var again = await LoginAsync("boss", "boss12345", "limit-co");
        Assert.Equal(403, Code(await J(await again.GetAsync("/system/tenant/list"))));
        Assert.Equal(403, Code(await J(await again.GetAsync("/system/config/list"))));
        Assert.Equal(tenantId, (await J(await again.GetAsync("/getInfo"))).GetProperty("user").GetProperty("tenantId").GetInt64());
    }

    // ------------------------------------------------------------------ 停用、修改、刪除、重設密碼
    [Fact]
    public async Task Disabling_and_enabling_a_tenant_takes_effect_immediately()
    {
        var (platform, id) = await CreateAsync("toggle-co");
        var boss = await LoginAsync("boss", "boss12345", "toggle-co");
        Assert.Equal(200, Code(await J(await boss.GetAsync("/system/user/list"))));

        Assert.Equal(200, Code(await J(await platform.PutAsJsonAsync("/system/tenant/changeStatus", new { tenantId = id, status = "1" }))));
        Assert.Equal(401, Code(await J(await boss.GetAsync("/system/user/list"))));       // 已登入的人立即失效，不必等快取過期
        Assert.NotEqual(200, Code(await LoginRawAsync("boss", "boss12345", "toggle-co")));  // 也無法再登入

        Assert.Equal(200, Code(await J(await platform.PutAsJsonAsync("/system/tenant/changeStatus", new { tenantId = id, status = "0" }))));
        Assert.Equal(200, Code(await J(await boss.GetAsync("/system/user/list"))));
    }

    [Fact]
    public async Task The_default_tenant_cannot_be_disabled_expired_or_deleted()
    {
        var platform = await LoginAsync("admin", "admin123", null);

        Assert.Contains("不可停用", (await J(await platform.PutAsJsonAsync("/system/tenant/changeStatus", new { tenantId = 1, status = "1" }))).GetProperty("msg").GetString());
        Assert.Contains("不可設定到期時間", (await J(await platform.PutAsJsonAsync("/system/tenant",
            new { tenantId = 1, tenantName = "預設租戶", expireTime = DateTime.Now.AddDays(1) }))).GetProperty("msg").GetString());
        Assert.Contains("不可刪除", (await J(await platform.DeleteAsync("/system/tenant/1"))).GetProperty("msg").GetString());
    }

    [Fact]
    public async Task Editing_updates_name_and_expiry_but_never_the_code()
    {
        var (platform, id) = await CreateAsync("edit-co");
        var future = DateTime.Now.AddDays(30);

        var edit = await J(await platform.PutAsJsonAsync("/system/tenant", new { tenantId = id, tenantName = "改過的名稱", expireTime = future, remark = "新備註" }));
        Assert.Equal(200, Code(edit));

        var info = (await J(await platform.GetAsync($"/system/tenant/{id}"))).GetProperty("data");
        Assert.Equal("edit-co", info.GetProperty("tenantCode").GetString());
        Assert.Equal("改過的名稱", info.GetProperty("tenantName").GetString());
        Assert.Equal(future.Date, info.GetProperty("expireTime").GetDateTime().Date);      // 以伺服器所在時區輸入與顯示

        Assert.Contains("到期時間必須晚於現在", (await J(await platform.PutAsJsonAsync("/system/tenant",
            new { tenantId = id, tenantName = "x", expireTime = DateTime.Now.AddDays(-2) }))).GetProperty("msg").GetString());
    }

    [Fact]
    public async Task Deleting_requires_a_disabled_tenant_and_removes_all_of_its_data()
    {
        var (platform, id) = await CreateAsync("gone-co");
        var boss = await LoginAsync("boss", "boss12345", "gone-co");
        await boss.PostAsJsonAsync("/system/post", new { postCode = "p1", postName = "職位一", postSort = 1, status = "0" });   // 讓租戶有些資料

        Assert.Contains("請先停用", (await J(await platform.DeleteAsync($"/system/tenant/{id}"))).GetProperty("msg").GetString());

        await platform.PutAsJsonAsync("/system/tenant/changeStatus", new { tenantId = id, status = "1" });
        Assert.Equal(200, Code(await J(await platform.DeleteAsync($"/system/tenant/{id}"))));

        using var scope = _multi.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<MarkKeDbContext>();
        Assert.False(await db.SysTenants.AnyAsync(t => t.TenantId == id));
        Assert.False(await db.SysUsers.IgnoreQueryFilters().AnyAsync(x => x.TenantId == id));
        Assert.False(await db.SysDepts.IgnoreQueryFilters().AnyAsync(x => x.TenantId == id));
        Assert.False(await db.SysRoles.IgnoreQueryFilters().AnyAsync(x => x.TenantId == id));
        Assert.False(await db.SysPosts.IgnoreQueryFilters().AnyAsync(x => x.TenantId == id));
        Assert.False(await db.SysLogininfors.IgnoreQueryFilters().AnyAsync(x => x.TenantId == id));
        Assert.False(await db.SysLoginPolicies.IgnoreQueryFilters().AnyAsync(x => x.TenantId == id));
        Assert.NotEqual(200, Code(await LoginRawAsync("boss", "boss12345", "gone-co")));

        // 其他租戶（預設租戶）的資料完全不受影響
        Assert.True(await db.SysUsers.AnyAsync(u => u.UserName == "admin"));
    }

    [Fact]
    public async Task Platform_can_reset_a_tenant_users_password()
    {
        var (platform, id) = await CreateAsync("pwd-co");

        var reset = await J(await platform.PutAsJsonAsync("/system/tenant/resetPwd", new { tenantId = id, userName = "boss", password = "newpass1" }));
        Assert.Equal(200, Code(reset));

        Assert.NotEqual(200, Code(await LoginRawAsync("boss", "boss12345", "pwd-co")));
        Assert.Equal(200, Code(await LoginRawAsync("boss", "newpass1", "pwd-co")));

        Assert.Contains("沒有這個使用者", (await J(await platform.PutAsJsonAsync("/system/tenant/resetPwd",
            new { tenantId = id, userName = "nobody", password = "newpass1" }))).GetProperty("msg").GetString());
        Assert.Contains("密碼長度", (await J(await platform.PutAsJsonAsync("/system/tenant/resetPwd",
            new { tenantId = id, userName = "boss", password = "1" }))).GetProperty("msg").GetString());
    }

    // ------------------------------------------------------------------ 日誌不可含密碼
    [Fact]
    public async Task Operation_log_never_records_passwords()
    {
        var (platform, id) = await CreateAsync("log-co", pwd: "SuperSecret99");
        await platform.PutAsJsonAsync("/system/tenant/resetPwd", new { tenantId = id, userName = "boss", password = "AnotherSecret77" });

        using var scope = _multi.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<MarkKeDbContext>();
        var logs = await db.SysOperLogs.Where(l => l.Title == "租戶管理").ToListAsync();
        Assert.True(logs.Count >= 2);
        Assert.All(logs, l =>
        {
            Assert.DoesNotContain("SuperSecret99", l.OperParam);
            Assert.DoesNotContain("AnotherSecret77", l.OperParam);
        });
        Assert.Contains(logs, l => l.OperParam.Contains("******"));
        Assert.Contains(logs, l => l.OperParam.Contains("log-co"));    // 其他欄位照常記錄
    }

    [Theory]
    [InlineData("{\"password\":\"abc\",\"user\":{\"userName\":\"x\",\"Password\":\"p2\",\"newPwd\":\"p3\"},\"list\":[{\"token\":\"t\"}]}")]
    public void MaskSensitive_masks_nested_password_like_fields_only(string json)
    {
        var masked = MarkKe.Framework.Aspect.LogAttribute.MaskSensitive(json);
        Assert.DoesNotContain("abc", masked);
        Assert.DoesNotContain("p2", masked);
        Assert.DoesNotContain("p3", masked);
        Assert.DoesNotContain("\"t\"", masked);
        Assert.Contains("\"userName\":\"x\"", masked);
        Assert.Equal("(參數無法解析，已略過)", MarkKe.Framework.Aspect.LogAttribute.MaskSensitive("不是 json {"));
    }

    // ------------------------------------------------------------------ 選單政策
    [Theory]
    [InlineData("system:tenant:list", true)]
    [InlineData("system:menu:edit", true)]
    [InlineData("monitor:cache:list", true)]
    [InlineData("tool:gen:code", true)]
    [InlineData("system:user:list,system:config:list", true)]    // 逗號串多個權限，其中一個是平台層級就算
    [InlineData("system:user:list", false)]
    [InlineData("monitor:online:list", false)]
    [InlineData("monitor:operlog:list", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Platform_only_permissions_are_recognised(string? perms, bool expected)
        => Assert.Equal(expected, TenantMenuPolicy.IsPlatformOnlyPerm(perms));

    // ------------------------------------------------------------------ 平台管理員進入租戶
    [Fact]
    public async Task Platform_admin_can_enter_a_tenant_see_and_write_its_data_then_leave()
    {
        var (platform, id) = await CreateAsync("enter-co");
        var boss = await LoginAsync("boss", "boss12345", "enter-co");

        var homeUsers = (await J(await platform.GetAsync("/system/user/list"))).GetProperty("total").GetInt32();
        Assert.Null(await ActingTenantCode(platform));

        var enter = await J(await platform.PostAsync($"/system/tenant/enter/{id}", null));
        Assert.Equal(200, Code(enter));
        Assert.Equal("enter-co", await ActingTenantCode(platform));

        // 看到的是該租戶的資料（只有 boss 一位），不是平台的
        var users = await J(await platform.GetAsync("/system/user/list"));
        Assert.Equal(1, users.GetProperty("total").GetInt32());
        Assert.Equal("boss", users.GetProperty("rows")[0].GetProperty("userName").GetString());
        Assert.Equal("enter-co 公司", (await J(await platform.GetAsync("/system/dept/list"))).GetProperty("data")[0].GetProperty("deptName").GetString());

        // 進入期間寫入的資料屬於該租戶，租戶管理員看得到，平台自己看不到
        Assert.Equal(200, Code(await J(await platform.PostAsJsonAsync("/system/post", new { postCode = "by-platform", postName = "平台代建", postSort = 1, status = "0" }))));
        var bossPosts = await J(await boss.GetAsync("/system/post/list?postCode=by-platform"));
        Assert.Equal(1, bossPosts.GetProperty("total").GetInt32());

        // 操作日誌記在該租戶，租戶看得到平台管理員做了什麼
        var bossLogs = await J(await boss.GetAsync("/monitor/operlog/list"));
        Assert.Contains(bossLogs.GetProperty("rows").EnumerateArray(), r => r.GetProperty("operName").GetString() == "admin");

        // 離開後回到平台自己的資料
        Assert.Equal(200, Code(await J(await platform.PostAsync("/system/tenant/leave", null))));
        Assert.Null(await ActingTenantCode(platform));
        Assert.Equal(homeUsers, (await J(await platform.GetAsync("/system/user/list"))).GetProperty("total").GetInt32());
        Assert.Equal(0, (await J(await platform.GetAsync("/system/post/list?postCode=by-platform"))).GetProperty("total").GetInt32());

        // 租戶管理員自己的連線全程不受影響
        Assert.Equal(200, Code(await J(await boss.GetAsync("/system/user/list"))));
    }

    private static async Task<string?> ActingTenantCode(HttpClient c)
    {
        var info = await J(await c.GetAsync("/getInfo"));
        return info.TryGetProperty("actingTenant", out var a) && a.ValueKind == JsonValueKind.Object ? a.GetProperty("tenantCode").GetString() : null;
    }

    [Fact]
    public async Task Only_the_platform_super_admin_can_enter_tenants()
    {
        var (platform, id) = await CreateAsync("noenter-co");
        var boss = await LoginAsync("boss", "boss12345", "noenter-co");

        Assert.Equal(403, Code(await J(await boss.PostAsync($"/system/tenant/enter/{id}", null))));     // 沒有權限

        // 平台管理員進入租戶，不影響租戶管理員自己的連線
        Assert.Equal(200, Code(await J(await platform.PostAsync($"/system/tenant/enter/{id}", null))));
        Assert.Null(await ActingTenantCode(boss));
        Assert.Equal("boss", (await J(await boss.GetAsync("/system/user/list"))).GetProperty("rows")[0].GetProperty("userName").GetString());
    }

    [Fact]
    public async Task Unusable_or_unknown_tenants_cannot_be_entered_and_a_tenant_that_goes_away_sends_the_admin_home()
    {
        var (platform, id) = await CreateAsync("away-co");

        Assert.Contains("租戶不存在", (await J(await platform.PostAsync("/system/tenant/enter/99999", null))).GetProperty("msg").GetString());

        await platform.PostAsync($"/system/tenant/enter/{id}", null);
        Assert.Equal("away-co", await ActingTenantCode(platform));

        // 進入期間租戶被停用：管理員自動回到平台，而不是被鎖在外面
        await platform.PutAsJsonAsync("/system/tenant/changeStatus", new { tenantId = id, status = "1" });
        Assert.Null(await ActingTenantCode(platform));
        Assert.Equal(200, Code(await J(await platform.GetAsync("/system/tenant/list"))));

        Assert.Contains("已停用", (await J(await platform.PostAsync($"/system/tenant/enter/{id}", null))).GetProperty("msg").GetString());
    }

    [Fact]
    public async Task Entering_is_refused_when_multi_tenancy_is_off()
    {
        var single = await _single.CreateAdminClientAsync();
        var j = await J(await single.PostAsync("/system/tenant/enter/1", null));
        Assert.NotEqual(200, Code(j));
        Assert.Contains("尚未啟用多租戶", j.GetProperty("msg").GetString());
    }

    // ------------------------------------------------------------------ 排程工作的執行租戶
    private async Task<long> AddJobAsync(HttpClient platform, string name, long? tenantId)
    {
        var body = new Dictionary<string, object>
        {
            ["jobName"] = name, ["jobGroup"] = "DEFAULT", ["invokeTarget"] = "ryTask.ryTenantInfo",
            ["cronExpression"] = "0 0 0 1 1 ? 2099", ["misfirePolicy"] = "3", ["concurrent"] = "1", ["status"] = "1"
        };
        if (tenantId is not null) body["tenantId"] = tenantId.Value;      // 沒指定就不帶欄位
        var j = await J(await platform.PostAsJsonAsync("/monitor/job", body));
        Assert.Equal(200, Code(j));
        var list = await J(await platform.GetAsync($"/monitor/job/list?jobName={Uri.EscapeDataString(name)}"));
        return list.GetProperty("rows")[0].GetProperty("jobId").GetInt64();
    }

    /// <summary>手動執行一次，等日誌出現後回傳（工作由排程器非同步執行）。</summary>
    private static async Task<JsonElement> RunAndWaitLogAsync(HttpClient platform, long jobId, string name)
    {
        Assert.Equal(200, Code(await J(await platform.PutAsJsonAsync("/monitor/job/run", new { jobId }))));
        for (var i = 0; i < 50; i++)
        {
            var logs = await J(await platform.GetAsync($"/monitor/jobLog/list?jobName={Uri.EscapeDataString(name)}"));
            if (logs.GetProperty("total").GetInt32() > 0) return logs.GetProperty("rows")[0];
            await Task.Delay(200);
        }
        throw new Xunit.Sdk.XunitException("工作沒有在 10 秒內留下執行日誌");
    }

    [Fact]
    public async Task A_job_runs_inside_the_tenant_it_is_assigned_to()
    {
        var (platform, id) = await CreateAsync("job-co");

        var jobId = await AddJobAsync(platform, "租戶工作-job-co", id);
        var log = await RunAndWaitLogAsync(platform, jobId, "租戶工作-job-co");

        Assert.Equal("0", log.GetProperty("status").GetString());
        var message = log.GetProperty("jobMessage").GetString();
        Assert.Contains("租戶：job-co", message);
        Assert.Contains($"租戶 {id}：共 1 位使用者", message);          // 只看得到這個租戶的使用者（boss 一位）

        // 預設租戶的工作看到的是平台自己的使用者，不是上面那個租戶的
        var homeJob = await AddJobAsync(platform, "平台工作-job-co", null);
        var homeLog = await RunAndWaitLogAsync(platform, homeJob, "平台工作-job-co");
        Assert.Contains("租戶 1：共", homeLog.GetProperty("jobMessage").GetString());
        Assert.DoesNotContain("共 1 位使用者", homeLog.GetProperty("jobMessage").GetString());
    }

    [Fact]
    public async Task A_job_assigned_to_a_disabled_tenant_does_not_run()
    {
        var (platform, id) = await CreateAsync("jobstop-co");
        var jobId = await AddJobAsync(platform, "停用租戶工作", id);
        await platform.PutAsJsonAsync("/system/tenant/changeStatus", new { tenantId = id, status = "1" });

        var log = await RunAndWaitLogAsync(platform, jobId, "停用租戶工作");
        Assert.Equal("1", log.GetProperty("status").GetString());                      // 記為失敗
        Assert.Contains("已停用", log.GetProperty("exceptionInfo").GetString());
        Assert.DoesNotContain("位使用者", log.GetProperty("jobMessage").GetString());   // 沒有對該租戶的資料做任何事
    }

    [Fact]
    public async Task Job_tenant_must_exist_defaults_to_platform_and_is_kept_when_editing()
    {
        var (platform, id) = await CreateAsync("jobedit-co");

        var bad = await J(await platform.PostAsJsonAsync("/monitor/job", new
        { jobName = "壞工作", jobGroup = "DEFAULT", invokeTarget = "ryTask.ryNoParams", cronExpression = "0 0 0 1 1 ? 2099", status = "1", tenantId = 99999 }));
        Assert.NotEqual(200, Code(bad));
        Assert.Contains("執行租戶不存在", bad.GetProperty("msg").GetString());

        var noTenant = await AddJobAsync(platform, "沒指定租戶", null);
        Assert.Equal(1, (await J(await platform.GetAsync($"/monitor/job/{noTenant}"))).GetProperty("data").GetProperty("tenantId").GetInt64());

        var jobId = await AddJobAsync(platform, "改名前", id);
        // 編輯時沒帶租戶欄位：維持原本指定的租戶，不會被悄悄改回預設
        await platform.PutAsJsonAsync("/monitor/job", new
        { jobId, jobName = "改名後", jobGroup = "DEFAULT", invokeTarget = "ryTask.ryNoParams", cronExpression = "0 0 0 1 1 ? 2099", status = "1" });
        Assert.Equal(id, (await J(await platform.GetAsync($"/monitor/job/{jobId}"))).GetProperty("data").GetProperty("tenantId").GetInt64());
    }

    [Fact]
    public async Task A_tenant_with_assigned_jobs_cannot_be_deleted_until_they_are_removed()
    {
        var (platform, id) = await CreateAsync("jobdel-co");
        var jobId = await AddJobAsync(platform, "擋住刪除的工作", id);
        await platform.PutAsJsonAsync("/system/tenant/changeStatus", new { tenantId = id, status = "1" });

        var blocked = await J(await platform.DeleteAsync($"/system/tenant/{id}"));
        Assert.NotEqual(200, Code(blocked));
        Assert.Contains("排程工作", blocked.GetProperty("msg").GetString());

        Assert.Equal(200, Code(await J(await platform.DeleteAsync($"/monitor/job/{jobId}"))));
        Assert.Equal(200, Code(await J(await platform.DeleteAsync($"/system/tenant/{id}"))));
    }
}
