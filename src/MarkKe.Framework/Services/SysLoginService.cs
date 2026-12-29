using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using MarkKe.Common.Abstractions;
using MarkKe.Common.Constants;
using MarkKe.Common.Exceptions;
using MarkKe.Common.Utils;
using MarkKe.Data;
using MarkKe.Data.Entities;
using MarkKe.Framework.Security;

namespace MarkKe.Framework.Services;

public class SysLoginService
{
    private readonly MarkKeDbContext _db;
    private readonly ICacheService _cache;
    private readonly TokenService _tokenService;
    private readonly PermissionService _permissionService;
    private readonly IEnumerable<IAuthProvider> _externalAuthProviders;
    private readonly ITenantContext _tenantContext;
    private readonly ITenantProvider _tenantProvider;
    private readonly IConfiguration _config;

    public SysLoginService(
        MarkKeDbContext db,
        ICacheService cache,
        TokenService tokenService,
        PermissionService permissionService,
        IEnumerable<IAuthProvider> externalAuthProviders,
        ITenantContext tenantContext,
        ITenantProvider tenantProvider,
        IConfiguration config)
    {
        _tenantContext = tenantContext;
        _tenantProvider = tenantProvider;
        _config = config;
        _db = db;
        _cache = cache;
        _tokenService = tokenService;
        _permissionService = permissionService;
        _externalAuthProviders = externalAuthProviders;
    }

    /// <summary>是否啟用多租戶（設定 Tenant:Enabled）。關閉時一律使用預設租戶，登入不需要租戶代碼。</summary>
    public bool IsTenantEnabled => _config.GetValue("Tenant:Enabled", false);

    /// <summary>
    /// 依租戶代碼決定這個請求的租戶（登入、註冊前呼叫）。代碼空白代表預設租戶。
    /// 租戶不存在、已停用、已到期都回同一句訊息，避免被用來探測有哪些租戶。
    /// </summary>
    private async Task UseTenantAsync(string? tenantCode)
    {
        if (!IsTenantEnabled) return;
        var tenantCodeValue = string.IsNullOrWhiteSpace(tenantCode) ? TenantConstants.DefaultTenantCode : tenantCode;
        var tenant = await _tenantProvider.FindByCodeAsync(tenantCodeValue);
        if (tenant is null || !tenant.IsUsable(DateTime.UtcNow))
            throw new ServiceException("租戶代碼不存在、已停用或已到期");
        if (_tenantContext is TenantContext writable) writable.Use(tenant.TenantId);
    }

    public async Task<string> LoginAsync(string username, string password, string? code, string? uuid, HttpContext? httpContext, string? tenantCode = null)
    {
        bool captchaEnabled = await IsCaptchaEnabledAsync();
        if (captchaEnabled)
        {
            await ValidateCaptchaAsync(code, uuid);
        }

        await UseTenantAsync(tenantCode);

        if (string.IsNullOrWhiteSpace(username) || string.IsNullOrWhiteSpace(password))
        {
            await RecordLogininforAsync(username, MarkKeConstants.Fail, "帳號或密碼不得為空", httpContext);
            throw new UserPasswordNotMatchException();
        }

        var user = await _db.SysUsers.FirstOrDefaultAsync(u => u.UserName == username && u.DelFlag == MarkKeConstants.DelFlagExist);
        if (user is null)
        {
            await RecordLogininforAsync(username, MarkKeConstants.Fail, "登入帳號不存在", httpContext);
            throw new UserPasswordNotMatchException();
        }

        if (user.Status == MarkKeConstants.Disable)
        {
            await RecordLogininforAsync(username, MarkKeConstants.Fail, "帳號已停用", httpContext);
            throw new ServiceException("對不起，您的帳號已停用");
        }

        // 若未來設定為 ad / radius 等外部認證，自動委派給對應的 IAuthProvider
        if (!string.Equals(user.AuthSource, "local", StringComparison.OrdinalIgnoreCase))
        {
            var provider = _externalAuthProviders.FirstOrDefault(p =>
                string.Equals(p.ProviderName, user.AuthSource, StringComparison.OrdinalIgnoreCase));
            if (provider is null)
            {
                await RecordLogininforAsync(username, MarkKeConstants.Fail, $"未設定外部認證提供者：{user.AuthSource}", httpContext);
                throw new ServiceException($"未設定外部認證提供者：{user.AuthSource}");
            }

            var extResult = await provider.AuthenticateAsync(username, password);
            if (!extResult.Succeeded)
            {
                await RecordLogininforAsync(username, MarkKeConstants.Fail, extResult.ErrorMessage ?? "外部認證失敗", httpContext);
                throw new UserPasswordNotMatchException();
            }
        }
        else
        {
            if (!SecurityUtils.VerifyPassword(password, user.Password ?? string.Empty))
            {
                await RecordLogininforAsync(username, MarkKeConstants.Fail, "密碼錯誤", httpContext);
                throw new UserPasswordNotMatchException();
            }
        }

        if (user.DeptId.HasValue)
        {
            user.Dept = await _db.SysDepts.FirstOrDefaultAsync(d => d.DeptId == user.DeptId.Value);
        }

        user.LoginIp = httpContext?.Connection.RemoteIpAddress?.ToString() ?? "127.0.0.1";
        user.LoginDate = DateTime.UtcNow;
        await _db.SaveChangesAsync();

        await RecordLogininforAsync(username, MarkKeConstants.Success, "登入成功", httpContext);

        var perms = await _permissionService.GetMenuPermissionAsync(user);
        var loginUser = new LoginUser
        {
            UserId = user.UserId,
            TenantId = user.TenantId,
            DeptId = user.DeptId,
            Permissions = perms,
            User = user
        };

        return await _tokenService.CreateTokenAsync(loginUser, httpContext);
    }

    // ------------------------------------------------------------------ 註冊
    public async Task<bool> IsRegisterEnabledAsync()
    {
        var cfg = await _db.SysConfigs.AsNoTracking().FirstOrDefaultAsync(c => c.ConfigKey == "sys.account.registerUser");
        return string.Equals(cfg?.ConfigValue, "true", StringComparison.OrdinalIgnoreCase);   // 未設定視為關閉
    }

    /// <summary>自助註冊：需系統參數 sys.account.registerUser=true；開啟驗證碼時一併驗證。建立的帳號沒有任何角色。</summary>
    public async Task RegisterAsync(string? username, string? password, string? code, string? uuid, HttpContext? httpContext, string? tenantCode = null)
    {
        if (!await IsRegisterEnabledAsync()) throw new ServiceException("當前系統沒有開啟註冊功能！");
        if (await IsCaptchaEnabledAsync()) await ValidateCaptchaAsync(code, uuid);
        await UseTenantAsync(tenantCode);

        username = username?.Trim();
        if (string.IsNullOrEmpty(username)) throw new ServiceException("使用者帳號不能為空");
        if (string.IsNullOrEmpty(password)) throw new ServiceException("使用者密碼不能為空");
        if (username.Length is < 2 or > 20) throw new ServiceException("帳號長度必須介於 2 和 20 個字元之間");
        if (password.Length is < 5 or > 20) throw new ServiceException("密碼長度必須介於 5 和 20 個字元之間");

        // 含已刪除的帳號一併視為已存在，避免復用舊帳號名稱造成紀錄混淆
        if (await _db.SysUsers.AnyAsync(u => u.UserName == username))
            throw new ServiceException($"註冊帳號「{username}」失敗，帳號已存在");

        var now = DateTime.UtcNow;
        _db.SysUsers.Add(new SysUser
        {
            UserName = username,
            NickName = username,
            Password = SecurityUtils.HashPassword(password),
            Status = MarkKeConstants.Normal,
            DelFlag = MarkKeConstants.DelFlagExist,
            CreateBy = username,
            CreateTime = now,
            PwdUpdateDate = now,
        });
        await _db.SaveChangesAsync();
        await RecordLogininforAsync(username, MarkKeConstants.Success, "註冊成功", httpContext);
    }

    // ------------------------------------------------------------------ 解鎖螢幕
    private const int UnlockMaxFailures = 5;
    private static readonly TimeSpan UnlockLockout = TimeSpan.FromMinutes(10);

    /// <summary>以目前登入者的密碼解除螢幕鎖定。連續錯誤 5 次後暫時封鎖 10 分鐘，防止在已登入的工作階段上暴力猜密碼。</summary>
    public async Task VerifyUnlockPasswordAsync(long userId, string? password)
    {
        var key = "unlock_err_cnt:" + userId;
        var failures = await _cache.GetAsync<int?>(key) ?? 0;
        if (failures >= UnlockMaxFailures)
            throw new ServiceException($"密碼錯誤次數過多，請 {(int)UnlockLockout.TotalMinutes} 分鐘後再試");

        var user = await _db.SysUsers.AsNoTracking().FirstOrDefaultAsync(u => u.UserId == userId && u.DelFlag == MarkKeConstants.DelFlagExist)
            ?? throw new ServiceException("使用者不存在");
        bool ok;
        if (string.IsNullOrEmpty(password)) ok = false;
        else if (string.Equals(user.AuthSource, "local", StringComparison.OrdinalIgnoreCase))
            ok = SecurityUtils.VerifyPassword(password, user.Password ?? string.Empty);
        else
        {
            var provider = _externalAuthProviders.FirstOrDefault(p => string.Equals(p.ProviderName, user.AuthSource, StringComparison.OrdinalIgnoreCase));
            ok = provider is not null && (await provider.AuthenticateAsync(user.UserName, password)).Succeeded;
        }

        if (!ok)
        {
            await _cache.SetAsync(key, failures + 1, UnlockLockout);
            throw new ServiceException("密碼錯誤");
        }
        await _cache.RemoveAsync(key);
    }

    public async Task<bool> IsCaptchaEnabledAsync()
    {
        var cfg = await _db.SysConfigs.AsNoTracking()
            .FirstOrDefaultAsync(c => c.ConfigKey == "sys.account.captchaEnabled");
        if (cfg is null) return true;
        return !string.Equals(cfg.ConfigValue, "false", StringComparison.OrdinalIgnoreCase);
    }

    private async Task ValidateCaptchaAsync(string? code, string? uuid)
    {
        var verifyKey = MarkKeConstants.CaptchaCodeKey + (uuid ?? string.Empty);
        var captcha = await _cache.GetAsync<string>(verifyKey);
        await _cache.RemoveAsync(verifyKey);

        if (string.IsNullOrEmpty(captcha))
            throw new CaptchaExpireException();

        if (!string.Equals(code?.Trim(), captcha, StringComparison.OrdinalIgnoreCase))
            throw new CaptchaException();
    }

    public async Task RecordLogininforAsync(string username, string status, string msg, HttpContext? httpContext)
    {
        var ua = httpContext?.Request.Headers.UserAgent.ToString() ?? string.Empty;
        _db.SysLogininfors.Add(new SysLogininfor
        {
            UserName = username,
            Ipaddr = httpContext?.Connection.RemoteIpAddress?.ToString() ?? "127.0.0.1",
            LoginLocation = "內網IP",
            Browser = TokenService.ParseBrowser(ua),
            Os = TokenService.ParseOs(ua),
            Status = status,
            Msg = msg,
            LoginTime = DateTime.UtcNow
        });
        await _db.SaveChangesAsync();
    }
}
