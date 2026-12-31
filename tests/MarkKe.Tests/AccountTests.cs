using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MarkKe.Common.Abstractions;
using MarkKe.Common.Constants;
using MarkKe.Data;

namespace MarkKe.Tests;

/// <summary>自助註冊（/register）與螢幕解鎖（/unlockscreen）。</summary>
public class AccountTests : IClassFixture<ApiFactory>
{
    private readonly ApiFactory _factory;
    public AccountTests(ApiFactory factory) => _factory = factory;

    private static async Task<JsonElement> J(HttpResponseMessage r) => await r.Content.ReadFromJsonAsync<JsonElement>();
    private static int Code(JsonElement j) => j.GetProperty("code").GetInt32();

    /// <summary>沿用舊的參數鍵名，內容改為設定預設租戶的登入原則（驗證碼、註冊開關已從「參數設定」搬到登入原則）。</summary>
    private async Task SetConfigAsync(string key, string value)
    {
        var on = string.Equals(value, "true", StringComparison.OrdinalIgnoreCase);
        await PolicyTestHelper.SetAsync(_factory.Services, p =>
        {
            if (key == "sys.account.captchaEnabled") p.CaptchaEnabled = on;
            else if (key == "sys.account.registerUser") p.RegisterEnabled = on;
            else throw new ArgumentException(key);
        });
    }

    private async Task<T> WithDb<T>(Func<MarkKeDbContext, Task<T>> f)
    {
        using var scope = _factory.Services.CreateScope();
        return await f(scope.ServiceProvider.GetRequiredService<MarkKeDbContext>());
    }

    private async Task<JsonElement> RegisterAsync(HttpClient c, string user, string pwd, string code = "", string uuid = "")
        => await J(await c.PostAsJsonAsync("/register", new { username = user, password = pwd, confirmPassword = pwd, code, uuid }));

    private async Task<HttpClient> LoginAsync(string user, string pwd)
    {
        var c = _factory.CreateClient();
        var j = await J(await c.PostAsJsonAsync("/login", new { username = user, password = pwd, code = "", uuid = "" }));
        Assert.Equal(200, Code(j));
        c.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", j.GetProperty("token").GetString());
        return c;
    }

    private async Task<JsonElement> UnlockAsync(HttpClient c, string? pwd)
        => await J(await c.PostAsJsonAsync("/unlockscreen", new { password = pwd }));

    /// <summary>驗證碼關閉、註冊開啟：之後的測試都是這個狀態。</summary>
    private async Task OpenRegistrationAsync()
    {
        await SetConfigAsync("sys.account.captchaEnabled", "false");
        await SetConfigAsync("sys.account.registerUser", "true");
    }

    // ------------------------------------------------------------------ 註冊
    [Fact]
    public async Task Register_is_disabled_by_default_and_creates_nothing()
    {
        await SetConfigAsync("sys.account.captchaEnabled", "false");
        await SetConfigAsync("sys.account.registerUser", "false");
        var c = _factory.CreateClient();
        var j = await RegisterAsync(c, "newbie1", "pass12345");
        Assert.NotEqual(200, Code(j));
        Assert.Contains("沒有開啟註冊功能", j.GetProperty("msg").GetString());
        Assert.False(await WithDb(db => db.SysUsers.AnyAsync(u => u.UserName == "newbie1")));
    }

    [Fact]
    public async Task CaptchaImage_reports_whether_registration_is_open()
    {
        var c = _factory.CreateClient();
        await SetConfigAsync("sys.account.registerUser", "false");
        Assert.False((await J(await c.GetAsync("/captchaImage"))).GetProperty("registerEnabled").GetBoolean());
        await SetConfigAsync("sys.account.registerUser", "true");
        Assert.True((await J(await c.GetAsync("/captchaImage"))).GetProperty("registerEnabled").GetBoolean());
    }

    [Fact]
    public async Task Register_creates_a_normal_user_who_can_log_in_and_has_no_roles()
    {
        await OpenRegistrationAsync();
        var c = _factory.CreateClient();
        var j = await RegisterAsync(c, "newbie2", "pass12345");
        Assert.True(Code(j) == 200, j.ToString());

        var u = await WithDb(db => db.SysUsers.AsNoTracking().SingleAsync(x => x.UserName == "newbie2"));
        Assert.Equal("newbie2", u.NickName);
        Assert.Equal("0", u.Status);
        Assert.Equal("0", u.DelFlag);
        Assert.StartsWith("$2", u.Password);                   // BCrypt 雜湊，不是明文
        Assert.NotEqual("pass12345", u.Password);
        Assert.False(await WithDb(db => db.SysUserRoles.AnyAsync(r => r.UserId == u.UserId)));
        Assert.True(await WithDb(db => db.SysLogininfors.AnyAsync(l => l.UserName == "newbie2" && l.Msg == "註冊成功")));

        // 能登入，但沒有管理權限
        var me = await LoginAsync("newbie2", "pass12345");
        Assert.Equal(200, Code(await J(await me.GetAsync("/getInfo"))));
        var list = await J(await me.GetAsync("/system/user/list"));
        Assert.NotEqual(200, Code(list));
    }

    [Theory]
    [InlineData("", "pass12345", "不能為空")]
    [InlineData("   ", "pass12345", "不能為空")]
    [InlineData("a", "pass12345", "帳號長度")]
    [InlineData("abcdefghijklmnopqrstu", "pass12345", "帳號長度")]
    [InlineData("okuser", "", "不能為空")]
    [InlineData("okuser", "1234", "密碼長度")]
    [InlineData("okuser", "123456789012345678901", "密碼長度")]
    public async Task Register_rejects_invalid_input(string user, string pwd, string expected)
    {
        await OpenRegistrationAsync();
        var before = await WithDb(db => db.SysUsers.CountAsync());
        var j = await RegisterAsync(_factory.CreateClient(), user, pwd);
        Assert.NotEqual(200, Code(j));
        Assert.Contains(expected, j.GetProperty("msg").GetString());
        Assert.Equal(before, await WithDb(db => db.SysUsers.CountAsync()));
    }

    [Fact]
    public async Task Register_rejects_duplicate_username_including_admin()
    {
        await OpenRegistrationAsync();
        var c = _factory.CreateClient();
        var j = await RegisterAsync(c, "admin", "pass12345");
        Assert.NotEqual(200, Code(j));
        Assert.Contains("已存在", j.GetProperty("msg").GetString());
        // 原本的 admin 密碼沒被動到
        var login = await J(await c.PostAsJsonAsync("/login", new { username = "admin", password = "admin123", code = "", uuid = "" }));
        Assert.Equal(200, Code(login));

        Assert.Equal(200, Code(await RegisterAsync(c, "dupuser", "pass12345")));
        Assert.NotEqual(200, Code(await RegisterAsync(c, "dupuser", "another999")));
        Assert.Equal(1, await WithDb(db => db.SysUsers.CountAsync(x => x.UserName == "dupuser")));
    }

    [Fact]
    public async Task Register_checks_captcha_when_enabled_and_the_code_is_single_use()
    {
        await SetConfigAsync("sys.account.registerUser", "true");
        await SetConfigAsync("sys.account.captchaEnabled", "true");
        try
        {
            var c = _factory.CreateClient();
            Assert.NotEqual(200, Code(await RegisterAsync(c, "capuser", "pass12345", "", "")));            // 沒帶驗證碼
            Assert.NotEqual(200, Code(await RegisterAsync(c, "capuser", "pass12345", "9", "no-such-uuid"))); // 過期／不存在

            var cap = await J(await c.GetAsync("/captchaImage"));
            var uuid = cap.GetProperty("uuid").GetString()!;
            var answer = await _factory.Services.GetRequiredService<ICacheService>().GetAsync<string>(MarkKeConstants.CaptchaCodeKey + uuid);
            Assert.False(string.IsNullOrEmpty(answer));

            var wrong = await RegisterAsync(c, "capuser", "pass12345", answer + "1", uuid);
            Assert.NotEqual(200, Code(wrong));
            Assert.False(await WithDb(db => db.SysUsers.AnyAsync(u => u.UserName == "capuser")));
            // 驗證碼錯誤後即作廢（一次性），同一組不能再用
            Assert.NotEqual(200, Code(await RegisterAsync(c, "capuser", "pass12345", answer, uuid)));

            var cap2 = await J(await c.GetAsync("/captchaImage"));
            var uuid2 = cap2.GetProperty("uuid").GetString()!;
            var answer2 = await _factory.Services.GetRequiredService<ICacheService>().GetAsync<string>(MarkKeConstants.CaptchaCodeKey + uuid2);
            Assert.False(string.IsNullOrEmpty(answer2));
            Assert.Equal(200, Code(await RegisterAsync(c, "capuser", "pass12345", answer2!, uuid2)));
        }
        finally { await SetConfigAsync("sys.account.captchaEnabled", "false"); }
    }

    // ------------------------------------------------------------------ 解鎖螢幕
    [Fact]
    public async Task Unlock_requires_login()
    {
        var j = await J(await _factory.CreateClient().PostAsJsonAsync("/unlockscreen", new { password = "admin123" }));
        Assert.Equal(401, Code(j));
    }

    [Fact]
    public async Task Unlock_accepts_the_current_users_password_and_rejects_others()
    {
        var c = await _factory.CreateAdminClientAsync();
        Assert.Equal(200, Code(await UnlockAsync(c, "admin123")));

        var bad = await UnlockAsync(c, "wrong-password");
        Assert.NotEqual(200, Code(bad));
        Assert.Equal("密碼錯誤", bad.GetProperty("msg").GetString());
        Assert.NotEqual(200, Code(await UnlockAsync(c, "")));
        Assert.NotEqual(200, Code(await UnlockAsync(c, null)));

        // 別人的密碼不能用來解鎖：用 admin 的 token 試另一個使用者的密碼
        await OpenRegistrationAsync();
        await RegisterAsync(_factory.CreateClient(), "otheruser", "otherpass1");
        Assert.NotEqual(200, Code(await UnlockAsync(c, "otherpass1")));
        Assert.Equal(200, Code(await UnlockAsync(c, "admin123")));
    }

    [Fact]
    public async Task Unlock_still_works_after_getInfo_which_blanks_the_cached_password()
    {
        var c = await _factory.CreateAdminClientAsync();
        Assert.Equal(200, Code(await J(await c.GetAsync("/getInfo"))));
        Assert.Equal(200, Code(await UnlockAsync(c, "admin123")));
        Assert.NotEqual(200, Code(await UnlockAsync(c, "wrong")));
    }

    [Fact]
    public async Task Unlock_locks_out_after_five_wrong_attempts_and_success_resets_the_counter()
    {
        await OpenRegistrationAsync();
        await RegisterAsync(_factory.CreateClient(), "lockuser", "lockpass1");
        var c = await LoginAsync("lockuser", "lockpass1");

        for (int i = 0; i < 4; i++) Assert.Equal("密碼錯誤", (await UnlockAsync(c, "bad" + i)).GetProperty("msg").GetString());
        Assert.Equal(200, Code(await UnlockAsync(c, "lockpass1")));          // 成功 → 計數歸零
        for (int i = 0; i < 4; i++) Assert.Equal("密碼錯誤", (await UnlockAsync(c, "bad" + i)).GetProperty("msg").GetString());   // 又 4 次仍未封鎖

        Assert.Equal("密碼錯誤", (await UnlockAsync(c, "bad-5th")).GetProperty("msg").GetString());   // 第 5 次錯誤
        var locked = await UnlockAsync(c, "lockpass1");                       // 封鎖中：連正確密碼也拒絕
        Assert.NotEqual(200, Code(locked));
        Assert.Contains("次數過多", locked.GetProperty("msg").GetString());

        // 封鎖只影響這個使用者，不影響其他人
        var admin = await _factory.CreateAdminClientAsync();
        Assert.Equal(200, Code(await UnlockAsync(admin, "admin123")));
    }
}
