using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MarkKe.Common.Abstractions;
using MarkKe.Common.Constants;
using MarkKe.Common.Core.Domain;
using MarkKe.Common.Utils;
using MarkKe.Framework.Security;
using MarkKe.Framework.Services;
using MarkKe.System.Services;

namespace MarkKe.Admin.Controllers;

public record LoginBody(string Username, string Password, string? Code, string? Uuid, string? TenantCode = null);
public record RegisterBody(string? Username, string? Password, string? Code, string? Uuid, string? TenantCode = null);
public record UnlockBody(string? Password);

[ApiController]
public class AuthController : ControllerBase
{
    private readonly SysLoginService _loginService;
    private readonly TokenService _tokenService;
    private readonly PermissionService _permissionService;
    private readonly SysMenuService _menuService;
    private readonly ICacheService _cache;
    private readonly ITenantContext _tenantContext;
    private readonly ITenantProvider _tenantProvider;

    public AuthController(
        SysLoginService loginService,
        TokenService tokenService,
        PermissionService permissionService,
        SysMenuService menuService,
        ICacheService cache,
        ITenantContext tenantContext,
        ITenantProvider tenantProvider)
    {
        _tenantContext = tenantContext;
        _tenantProvider = tenantProvider;
        _loginService = loginService;
        _tokenService = tokenService;
        _permissionService = permissionService;
        _menuService = menuService;
        _cache = cache;
    }

    /// <summary>網站標題等公開設定。標題來自設定檔 Site:Title（安裝程式的「網站標題」欄位會寫進去），沒設定時回傳空值，前端用建置時的預設標題。</summary>
    [AllowAnonymous]
    [HttpGet("siteConfig")]
    public IActionResult GetSiteConfig([FromServices] IConfiguration configuration)
    {
        var title = configuration["Site:Title"]?.Trim();
        var ajax = AjaxResult.Success();
        ajax["title"] = string.IsNullOrEmpty(title) ? null : title;
        return Ok(ajax);
    }

    [AllowAnonymous]
    [HttpGet("captchaImage")]
    public async Task<IActionResult> GetCaptchaImage([FromQuery] string? tenantCode = null)
    {
        // 驗證碼、註冊是否開放都是租戶的登入原則：依登入頁填的租戶代碼決定；
        // 代碼不存在、停用或到期時改用預設租戶（平台）的原則，不透露租戶是否存在
        if (_loginService.IsTenantEnabled) await _loginService.UseTenantForPublicPageAsync(tenantCode);
        var ajax = AjaxResult.Success();
        var captchaEnabled = await _loginService.IsCaptchaEnabledAsync();
        ajax["captchaEnabled"] = captchaEnabled;
        ajax["tenantEnabled"] = _loginService.IsTenantEnabled;   // 登入頁據此顯示「租戶代碼」欄位
        ajax["registerEnabled"] = await _loginService.IsRegisterEnabledAsync();   // 登入頁據此顯示「立即註冊」
        if (!captchaEnabled) return Ok(ajax);

        var uuid = Guid.NewGuid().ToString("N");
        var (code, img) = CaptchaGenerator.GenerateMathCaptcha();
        await _cache.SetAsync(MarkKeConstants.CaptchaCodeKey + uuid, code, TimeSpan.FromMinutes(2));

        ajax["uuid"] = uuid;
        ajax["img"] = img;
        return Ok(ajax);
    }

    [AllowAnonymous]
    [HttpPost("login")]
    public async Task<IActionResult> Login([FromBody] LoginBody body)
    {
        var result = await _loginService.LoginAsync(body.Username, body.Password, body.Code, body.Uuid, HttpContext, body.TenantCode);
        var ajax = AjaxResult.Success();
        ajax["token"] = result.Token;
        ajax["pwdChangeRequired"] = result.PwdChangeRequired;   // true：前端先帶使用者去改密碼
        return Ok(ajax);
    }

    /// <summary>自助註冊（需開啟系統參數 sys.account.registerUser）。</summary>
    [AllowAnonymous]
    [HttpPost("register")]
    public async Task<IActionResult> Register([FromBody] RegisterBody body)
    {
        await _loginService.RegisterAsync(body.Username, body.Password, body.Code, body.Uuid, HttpContext, body.TenantCode);
        return Ok(AjaxResult.Success());
    }

    /// <summary>以目前登入者的密碼解除前端螢幕鎖定。</summary>
    [Authorize]
    [HttpPost("unlockscreen")]
    public async Task<IActionResult> UnlockScreen([FromBody] UnlockBody body)
    {
        var loginUser = HttpContext.Items["LoginUser"] as LoginUser;
        if (loginUser is null) return Ok(AjaxResult.Error(401, "未登入"));
        await _loginService.VerifyUnlockPasswordAsync(loginUser.UserId, body.Password);
        return Ok(AjaxResult.Success());
    }

    [AllowAnonymous]
    [HttpPost("logout")]
    public async Task<IActionResult> Logout()
    {
        var loginUser = await _tokenService.GetLoginUserAsync(HttpContext);
        if (loginUser is not null)
        {
            await _tokenService.DelLoginUserAsync(loginUser.Token);
            await _loginService.RecordLogininforAsync(loginUser.User.UserName, MarkKeConstants.Success, "登出成功", HttpContext);
        }
        return Ok(AjaxResult.Success("登出成功"));
    }

    [Authorize]
    [HttpGet("getInfo")]
    public async Task<IActionResult> GetInfo()
    {
        var loginUser = HttpContext.Items["LoginUser"] as LoginUser;
        if (loginUser is null) return Ok(AjaxResult.Error(401, "未登入"));

        var user = loginUser.User;
        user.Password = null;
        var roles = await _permissionService.GetRolePermissionAsync(user);
        var permissions = await _permissionService.GetMenuPermissionAsync(user);

        var ajax = AjaxResult.Success();
        ajax["user"] = user;
        ajax["roles"] = roles;
        ajax["permissions"] = permissions;
        ajax["pwdChangeRequired"] = loginUser.PwdChangeRequired;

        // 平台管理員目前進入了哪個租戶（沒有就是 null），前端據此顯示提示列
        if (_tenantContext.TenantId != _tenantContext.HomeTenantId)
        {
            var t = await _tenantProvider.FindByIdAsync(_tenantContext.TenantId);
            ajax["actingTenant"] = t is null ? null : new { tenantId = t.TenantId, tenantCode = t.TenantCode, tenantName = t.TenantName };
        }
        return Ok(ajax);
    }

    [Authorize]
    [HttpGet("getRouters")]
    public async Task<IActionResult> GetRouters()
    {
        var loginUser = HttpContext.Items["LoginUser"] as LoginUser;
        if (loginUser is null) return Ok(AjaxResult.Error(401, "未登入"));

        var menus = await _menuService.SelectMenuTreeByUserIdAsync(loginUser.UserId);
        return Ok(AjaxResult.Success(_menuService.BuildRouters(menus)));
    }
}
