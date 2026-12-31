using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MarkKe.Common.Abstractions;
using MarkKe.Data;
using MarkKe.Data.Entities;

namespace MarkKe.Tests;

/// <summary>登入原則：密碼規則、初始密碼與強制改密碼、密碼有效期、失敗鎖定，以及每個租戶各自一份。</summary>
public class LoginPolicyTests : IClassFixture<ApiFactory>, IDisposable
{
    private readonly ApiFactory _f;
    private readonly WebApplicationFactory<Program> _multi;

    public LoginPolicyTests(ApiFactory factory)
    {
        _f = factory;
        _multi = factory.WithWebHostBuilder(b => b.UseSetting("Tenant:Enabled", "true"));
    }

    public void Dispose() => _multi.Dispose();

    private static async Task<JsonElement> J(HttpResponseMessage r) => await r.Content.ReadFromJsonAsync<JsonElement>();
    private static int Code(JsonElement j) => j.GetProperty("code").GetInt32();
    private static string Msg(JsonElement j) => j.TryGetProperty("msg", out var m) ? m.GetString() ?? "" : "";

    /// <summary>每個測試先把預設租戶的原則重設成「預設值但關閉驗證碼」，彼此不互相影響。</summary>
    private async Task ResetAsync(Action<LoginPolicy>? change = null, WebApplicationFactory<Program>? f = null)
    {
        var p = LoginPolicy.Default;
        p.CaptchaEnabled = false;
        change?.Invoke(p);
        await PolicyTestHelper.ReplaceAsync((f ?? _f).Services, p);
    }

    private static async Task<JsonElement> RawLogin(HttpClient c, string user, string pwd, string? tenantCode = null)
        => await J(await c.PostAsJsonAsync("/login", new { username = user, password = pwd, code = "", uuid = "", tenantCode }));

    private static HttpClient WithToken(HttpClient c, JsonElement login)
    {
        c.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", login.GetProperty("token").GetString());
        return c;
    }

    private async Task<HttpClient> AdminAsync() => await _f.CreateAdminClientAsync();

    private static async Task<JsonElement> AddUser(HttpClient admin, string name, string? password)
        => await J(await admin.PostAsJsonAsync("/system/user", new { userName = name, nickName = name, password }));

    private async Task<T> WithDb<T>(Func<MarkKeDbContext, Task<T>> f, WebApplicationFactory<Program>? factory = null)
    {
        using var scope = (factory ?? _f).Services.CreateScope();
        return await f(scope.ServiceProvider.GetRequiredService<MarkKeDbContext>());
    }

    // ------------------------------------------------------------------ 設定頁 API
    [Fact]
    public async Task Policy_api_returns_defaults_saves_changes_and_validates()
    {
        await ResetAsync();
        var admin = await AdminAsync();

        var got = await J(await admin.GetAsync("/system/loginPolicy"));
        Assert.Equal(200, Code(got));
        Assert.Equal(5, got.GetProperty("data").GetProperty("minLength").GetInt32());
        Assert.Equal(20, got.GetProperty("defaults").GetProperty("maxLength").GetInt32());

        var ok = await J(await admin.PutAsJsonAsync("/system/loginPolicy",
            new { captchaEnabled = false, minLength = 8, maxLength = 30, requireDigit = true, initialPassword = "Init1234", maxLoginFailures = 4, lockoutMinutes = 5 }));
        Assert.Equal(200, Code(ok));
        var after = (await J(await admin.GetAsync("/system/loginPolicy"))).GetProperty("data");
        Assert.Equal(8, after.GetProperty("minLength").GetInt32());
        Assert.True(after.GetProperty("requireDigit").GetBoolean());
        Assert.Equal(4, after.GetProperty("maxLoginFailures").GetInt32());

        foreach (var (body, expect) in new (object, string)[]
        {
            (new { minLength = 10, maxLength = 6, initialPassword = "abcdefghij" }, "最大長度"),
            (new { minLength = 3, requireLetter = true, requireDigit = true, requireSpecial = true, requireUpperAndLower = true, initialPassword = "aA1!" }, "最小長度"),
            (new { minLength = 8, requireDigit = true, initialPassword = "noDigitsHere" }, "初始密碼"),
            (new { passwordValidDays = -1 }, "有效天數"),
            (new { maxLoginFailures = 3, lockoutMinutes = 0 }, "鎖定時間"),
        })
        {
            var bad = await J(await admin.PutAsJsonAsync("/system/loginPolicy", body));
            Assert.NotEqual(200, Code(bad));
            Assert.Contains(expect, Msg(bad));
        }
        Assert.Equal(8, (await J(await admin.GetAsync("/system/loginPolicy"))).GetProperty("data").GetProperty("minLength").GetInt32());   // 驗證失敗不會改到
    }

    // ------------------------------------------------------------------ 密碼規則
    [Fact]
    public async Task Password_rules_apply_to_create_reset_self_change_and_register()
    {
        await ResetAsync(p => { p.MinLength = 8; p.RequireLetter = true; p.RequireDigit = true; p.RegisterEnabled = true; });
        var admin = await AdminAsync();

        Assert.Contains("數字", Msg(await AddUser(admin, "rule_a", "abcdefgh")));
        Assert.Contains("長度", Msg(await AddUser(admin, "rule_b", "a1")));
        Assert.Equal(200, Code(await AddUser(admin, "rule_c", "abcd1234")));

        var id = await WithDb(db => db.SysUsers.Where(u => u.UserName == "rule_c").Select(u => u.UserId).SingleAsync());
        var reset = await J(await admin.PutAsJsonAsync("/system/user/resetPwd", new { userId = id, password = "weakpass" }));
        Assert.Contains("數字", Msg(reset));
        Assert.Equal(200, Code(await J(await admin.PutAsJsonAsync("/system/user/resetPwd", new { userId = id, password = "strong123" }))));

        var me = WithToken(_f.CreateClient(), await RawLogin(_f.CreateClient(), "rule_c", "strong123"));
        Assert.Contains("數字", Msg(await J(await me.PutAsync("/system/user/profile/updatePwd?oldPassword=strong123&newPassword=onlyletters", null))));
        Assert.Equal(200, Code(await J(await me.PutAsync("/system/user/profile/updatePwd?oldPassword=strong123&newPassword=better456", null))));

        var reg = await J(await _f.CreateClient().PostAsJsonAsync("/register", new { username = "rule_reg", password = "12345678", code = "", uuid = "" }));
        Assert.Contains("英文字母", Msg(reg));
        Assert.Equal(200, Code(await J(await _f.CreateClient().PostAsJsonAsync("/register", new { username = "rule_reg", password = "abc12345", code = "", uuid = "" }))));
    }

    [Fact]
    public void Password_rule_checks_each_requirement()
    {
        var p = new LoginPolicy { MinLength = 8, MaxLength = 12, RequireLetter = true, RequireUpperAndLower = true, RequireDigit = true, RequireSpecial = true };
        Assert.Null(p.CheckPassword("Abcdef1!"));
        Assert.Contains("長度", p.CheckPassword("Ab1!"));
        Assert.Contains("長度", p.CheckPassword("Abcdefghij1!2"));
        Assert.Contains("大寫與小寫", p.CheckPassword("abcdef1!"));
        Assert.Contains("數字", p.CheckPassword("Abcdefg!"));
        Assert.Contains("特殊符號", p.CheckPassword("Abcdefg1"));
        Assert.Contains("英文字母", new LoginPolicy { RequireLetter = true }.CheckPassword("123456"));
        Assert.Null(new LoginPolicy().CheckPassword("anything"));
        Assert.Equal("8–12 個字元、含英文字母、含大小寫、含數字、含特殊符號", p.DescribePasswordRule());
        // 損壞或空白的設定不會讓登入壞掉
        Assert.Equal(5, LoginPolicy.FromJson("{not json").MinLength);
        Assert.Equal(5, LoginPolicy.FromJson(null).MinLength);
        Assert.Equal(12, LoginPolicy.FromJson("{\"maxLength\":12}").MaxLength);     // 缺少的欄位用預設值
    }

    // ------------------------------------------------------------------ 初始密碼與強制改密碼
    [Fact]
    public async Task Initial_password_with_forced_change_blocks_everything_until_the_user_changes_it()
    {
        await ResetAsync(p => { p.InitialPassword = "Init#2024"; p.ForceChangeInitialPassword = true; });
        var admin = await AdminAsync();
        Assert.Equal(200, Code(await AddUser(admin, "force_u", null)));                    // 沒填密碼 → 用初始密碼

        var login = await RawLogin(_f.CreateClient(), "force_u", "Init#2024");
        Assert.Equal(200, Code(login));
        Assert.True(login.GetProperty("pwdChangeRequired").GetBoolean());

        var c = WithToken(_f.CreateClient(), login);
        var blocked = await J(await c.GetAsync("/system/dept/list"));
        Assert.Equal(461, Code(blocked));
        Assert.True(blocked.GetProperty("pwdChangeRequired").GetBoolean());
        Assert.Equal(200, Code(await J(await c.GetAsync("/getInfo"))));                    // 這幾個仍可用，前端才能顯示畫面
        Assert.Equal(200, Code(await J(await c.GetAsync("/getRouters"))));
        Assert.Equal(200, Code(await J(await c.GetAsync("/system/user/profile"))));
        Assert.True((await J(await c.GetAsync("/getInfo"))).GetProperty("pwdChangeRequired").GetBoolean());

        Assert.Equal(200, Code(await J(await c.PutAsync("/system/user/profile/updatePwd?oldPassword=Init%232024&newPassword=Mine54321", null))));
        Assert.NotEqual(461, Code(await J(await c.GetAsync("/system/dept/list"))));        // 同一個登入狀態立刻解除，不必重新登入
        Assert.False((await RawLogin(_f.CreateClient(), "force_u", "Mine54321")).GetProperty("pwdChangeRequired").GetBoolean());
    }

    [Fact]
    public async Task Admin_reset_requires_a_change_again_only_when_the_policy_says_so()
    {
        var admin = await AdminAsync();
        await ResetAsync(p => p.ForceChangeInitialPassword = false);
        Assert.Equal(200, Code(await AddUser(admin, "noforce_u", "Abc12345")));
        Assert.False((await RawLogin(_f.CreateClient(), "noforce_u", "Abc12345")).GetProperty("pwdChangeRequired").GetBoolean());

        await ResetAsync(p => p.ForceChangeInitialPassword = true);
        var id = await WithDb(db => db.SysUsers.Where(u => u.UserName == "noforce_u").Select(u => u.UserId).SingleAsync());
        Assert.Equal(200, Code(await J(await admin.PutAsJsonAsync("/system/user/resetPwd", new { userId = id, password = "Reset12345" }))));
        Assert.True((await RawLogin(_f.CreateClient(), "noforce_u", "Reset12345")).GetProperty("pwdChangeRequired").GetBoolean());
    }

    // ------------------------------------------------------------------ 密碼有效期
    [Fact]
    public async Task Expired_passwords_require_a_change_and_zero_days_means_never()
    {
        await ResetAsync(p => p.PasswordValidDays = 30);
        var admin = await AdminAsync();
        Assert.Equal(200, Code(await AddUser(admin, "exp_old", "Abc12345")));
        Assert.Equal(200, Code(await AddUser(admin, "exp_new", "Abc12345")));
        await WithDb(async db =>
        {
            await db.SysUsers.Where(u => u.UserName == "exp_old").ExecuteUpdateAsync(s => s.SetProperty(u => u.PwdUpdateDate, DateTime.UtcNow.AddDays(-31)));
            await db.SysUsers.Where(u => u.UserName == "exp_new").ExecuteUpdateAsync(s => s.SetProperty(u => u.PwdUpdateDate, DateTime.UtcNow.AddDays(-29)));
            return 0;
        });
        Assert.True((await RawLogin(_f.CreateClient(), "exp_old", "Abc12345")).GetProperty("pwdChangeRequired").GetBoolean());
        Assert.False((await RawLogin(_f.CreateClient(), "exp_new", "Abc12345")).GetProperty("pwdChangeRequired").GetBoolean());

        await ResetAsync(p => p.PasswordValidDays = 0);
        Assert.False((await RawLogin(_f.CreateClient(), "exp_old", "Abc12345")).GetProperty("pwdChangeRequired").GetBoolean());
    }

    // ------------------------------------------------------------------ 失敗鎖定
    [Fact]
    public async Task Repeated_failures_lock_the_account_and_a_success_resets_the_counter()
    {
        await ResetAsync(p => { p.MaxLoginFailures = 3; p.LockoutMinutes = 10; });
        var admin = await AdminAsync();
        Assert.Equal(200, Code(await AddUser(admin, "lock_u", "Abc12345")));
        Assert.Equal(200, Code(await AddUser(admin, "lock_other", "Abc12345")));
        var c = _f.CreateClient();

        Assert.NotEqual(200, Code(await RawLogin(c, "lock_u", "bad1")));
        Assert.NotEqual(200, Code(await RawLogin(c, "lock_u", "bad2")));
        Assert.Equal(200, Code(await RawLogin(c, "lock_u", "Abc12345")));                   // 成功後歸零
        Assert.NotEqual(200, Code(await RawLogin(c, "lock_u", "bad3")));
        Assert.NotEqual(200, Code(await RawLogin(c, "lock_u", "bad4")));
        Assert.NotEqual(200, Code(await RawLogin(c, "lock_u", "bad5")));

        var locked = await RawLogin(c, "lock_u", "Abc12345");                               // 已鎖定：連正確密碼也不行
        Assert.NotEqual(200, Code(locked));
        Assert.Contains("10 分鐘", Msg(locked));
        Assert.Equal(200, Code(await RawLogin(c, "lock_other", "Abc12345")));               // 不影響別人

        // 帳號不存在也會計數與鎖定，不能用「有沒有被鎖」來探測帳號
        for (var i = 0; i < 3; i++) await RawLogin(c, "ghost_user", "x");
        Assert.Contains("分鐘", Msg(await RawLogin(c, "ghost_user", "x")));

        var failLogs = await WithDb(db => db.SysLogininfors.CountAsync(l => l.UserName == "lock_u" && l.Msg.Contains("鎖定")));
        Assert.True(failLogs >= 1);                                                         // 鎖定留下登入紀錄
    }

    [Fact]
    public async Task Lockout_can_be_turned_off()
    {
        await ResetAsync(p => p.MaxLoginFailures = 0);
        var admin = await AdminAsync();
        Assert.Equal(200, Code(await AddUser(admin, "nolock_u", "Abc12345")));
        var c = _f.CreateClient();
        for (var i = 0; i < 12; i++) await RawLogin(c, "nolock_u", "wrong");
        Assert.Equal(200, Code(await RawLogin(c, "nolock_u", "Abc12345")));
    }

    // ------------------------------------------------------------------ 租戶各自一份
    private async Task<HttpClient> PlatformAsync()
    {
        await PolicyTestHelper.SetAsync(_multi.Services, p => p.CaptchaEnabled = false);
        var c = _multi.CreateClient();
        return WithToken(c, await RawLogin(c, "admin", "admin123"));
    }

    private async Task CreateTenantAsync(HttpClient platform, string code)
    {
        var j = await J(await platform.PostAsJsonAsync("/system/tenant", new { tenantCode = code, tenantName = code + " 公司", adminUserName = "boss", adminPassword = "Boss12345" }));
        Assert.Equal(200, Code(j));
    }

    [Fact]
    public async Task Each_tenant_has_its_own_policy_and_tenant_admins_can_edit_only_their_own()
    {
        var platform = await PlatformAsync();
        await CreateTenantAsync(platform, "pol-a");
        await PolicyTestHelper.SetAsync(_multi.Services, p => { p.CaptchaEnabled = false; p.MinLength = 10; }, "pol-a");
        await PolicyTestHelper.SetAsync(_multi.Services, p => { p.CaptchaEnabled = false; p.MinLength = 5; });

        var boss = WithToken(_multi.CreateClient(), await RawLogin(_multi.CreateClient(), "boss", "Boss12345", "pol-a"));
        Assert.Equal(10, (await J(await boss.GetAsync("/system/loginPolicy"))).GetProperty("data").GetProperty("minLength").GetInt32());
        Assert.Contains("長度", Msg(await AddUser(boss, "a_user", "short1")));              // 租戶 A 要求 10 個字元
        Assert.Equal(200, Code(await AddUser(platform, "p_user", "short1")));               // 預設租戶只要 5 個

        // 租戶管理員改自己的原則，不影響預設租戶
        Assert.Equal(200, Code(await J(await boss.PutAsJsonAsync("/system/loginPolicy", new { captchaEnabled = false, minLength = 6, maxLength = 20, initialPassword = "abcdef" }))));
        Assert.Equal(6, (await J(await boss.GetAsync("/system/loginPolicy"))).GetProperty("data").GetProperty("minLength").GetInt32());
        Assert.Equal(5, (await J(await platform.GetAsync("/system/loginPolicy"))).GetProperty("data").GetProperty("minLength").GetInt32());

        // 平台管理員替租戶重設密碼，用該租戶自己的規則檢查
        await PolicyTestHelper.SetAsync(_multi.Services, p => { p.RequireDigit = true; p.MinLength = 6; }, "pol-a");
        var weak = await J(await platform.PutAsJsonAsync("/system/tenant/resetPwd", new { tenantId = await TenantId("pol-a"), userName = "boss", password = "nodigits" }));
        Assert.Contains("數字", Msg(weak));
    }

    private Task<long> TenantId(string code) => WithDb(db => db.SysTenants.Where(t => t.TenantCode == code).Select(t => t.TenantId).SingleAsync(), _multi);

    [Fact]
    public async Task Captcha_and_registration_on_the_login_page_follow_the_tenant_code()
    {
        var platform = await PlatformAsync();
        await CreateTenantAsync(platform, "pol-b");
        await PolicyTestHelper.SetAsync(_multi.Services, p => { p.CaptchaEnabled = true; p.RegisterEnabled = true; }, "pol-b");
        await PolicyTestHelper.SetAsync(_multi.Services, p => { p.CaptchaEnabled = false; p.RegisterEnabled = false; });
        var anon = _multi.CreateClient();

        var home = await J(await anon.GetAsync("/captchaImage"));
        Assert.False(home.GetProperty("captchaEnabled").GetBoolean());
        Assert.False(home.GetProperty("registerEnabled").GetBoolean());

        var b = await J(await anon.GetAsync("/captchaImage?tenantCode=pol-b"));
        Assert.True(b.GetProperty("captchaEnabled").GetBoolean());
        Assert.True(b.GetProperty("registerEnabled").GetBoolean());
        Assert.False(string.IsNullOrEmpty(b.GetProperty("uuid").GetString()));

        // 不存在的租戶代碼：回預設租戶的設定，看不出租戶存在與否
        var ghost = await J(await anon.GetAsync("/captchaImage?tenantCode=no-such"));
        Assert.False(ghost.GetProperty("captchaEnabled").GetBoolean());

        // 租戶 B 有驗證碼：沒帶驗證碼登入會先被驗證碼擋下；代碼錯誤要等驗證碼通過才會被告知
        var noCaptcha = await RawLogin(anon, "boss", "Boss12345", "pol-b");
        Assert.NotEqual(200, Code(noCaptcha));
        Assert.DoesNotContain("租戶", Msg(noCaptcha));
    }

    [Fact]
    public async Task Self_registration_creates_the_user_in_the_tenant_that_opened_it()
    {
        var platform = await PlatformAsync();
        await CreateTenantAsync(platform, "pol-c");
        await PolicyTestHelper.SetAsync(_multi.Services, p => { p.CaptchaEnabled = false; p.RegisterEnabled = true; }, "pol-c");
        await PolicyTestHelper.SetAsync(_multi.Services, p => { p.CaptchaEnabled = false; p.RegisterEnabled = false; });
        var anon = _multi.CreateClient();

        Assert.Contains("沒有開啟註冊", Msg(await J(await anon.PostAsJsonAsync("/register", new { username = "selfreg", password = "Abc12345", code = "", uuid = "" }))));   // 預設租戶沒開
        Assert.Equal(200, Code(await J(await anon.PostAsJsonAsync("/register", new { username = "selfreg", password = "Abc12345", code = "", uuid = "", tenantCode = "pol-c" }))));
        var tid = await TenantId("pol-c");
        Assert.True(await WithDb(db => db.SysUsers.IgnoreQueryFilters().AnyAsync(u => u.UserName == "selfreg" && u.TenantId == tid), _multi));
    }

    // ------------------------------------------------------------------ 舊參數搬遷
    [Fact]
    public async Task Legacy_config_values_are_moved_into_the_default_policy_once()
    {
        using var target = TestDatabase.Create();
        await using var db = new MarkKeDbContext(target.Options());
        await DatabaseSeeder.InitializeAsync(db);
        Assert.False(await db.SysConfigs.AnyAsync(c => c.ConfigKey.StartsWith("sys.account.") || c.ConfigKey == "sys.user.initPassword"));   // 新資料庫不再有這些參數

        db.SysConfigs.AddRange(
            new SysConfig { ConfigName = "初始密碼", ConfigKey = "sys.user.initPassword", ConfigValue = "Start#99", ConfigType = "Y" },
            new SysConfig { ConfigName = "字元", ConfigKey = "sys.account.chrtype", ConfigValue = "4", ConfigType = "Y" },
            new SysConfig { ConfigName = "提醒", ConfigKey = "sys.account.initPasswordModify", ConfigValue = "1", ConfigType = "Y" });
        db.SysLoginPolicies.RemoveRange(await db.SysLoginPolicies.ToListAsync());
        await db.SaveChangesAsync();

        await DatabaseSeeder.InitializeAsync(db);
        var p = LoginPolicy.FromJson((await db.SysLoginPolicies.SingleAsync()).PolicyJson);
        Assert.Equal("Start#99", p.InitialPassword);
        Assert.True(p.RequireLetter && p.RequireDigit && p.RequireSpecial);
        Assert.True(p.ForceChangeInitialPassword);
        Assert.False(await db.SysConfigs.AnyAsync(c => c.ConfigKey == "sys.account.chrtype"));

        await DatabaseSeeder.InitializeAsync(db);                                           // 再跑不會重複
        Assert.Equal(1, await db.SysLoginPolicies.CountAsync());
    }
}
