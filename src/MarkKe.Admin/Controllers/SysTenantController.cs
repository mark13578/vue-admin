using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MarkKe.Common.Abstractions;
using MarkKe.Common.Core.Domain;
using MarkKe.Common.Utils;
using MarkKe.Common.Core.Page;
using MarkKe.Framework.Aspect;
using MarkKe.Framework.Security;
using MarkKe.Framework.Services;
using MarkKe.System.Services;

namespace MarkKe.Admin.Controllers;

public record TenantEditBody(long TenantId, string? TenantName, DateTime? ExpireTime, string? Remark);
public record TenantStatusBody(long TenantId, string Status);
public record TenantResetPwdBody(long TenantId, string UserName, string Password);

/// <summary>租戶管理。只有平台（預設租戶）的管理員可用，其他租戶即使有權限字串也會被服務層拒絕。</summary>
[Authorize]
[ApiController]
[Route("system/tenant")]
public class SysTenantController : ControllerBase
{
    private readonly SysTenantService _tenantService;
    private readonly SysLoginService _loginService;
    private readonly ITenantProvider _tenantProvider;
    private readonly ITenantContext _tenantContext;
    private readonly TokenService _tokenService;
    private readonly TenantDatabaseService _dbs;

    public SysTenantController(SysTenantService tenantService, SysLoginService loginService,
        ITenantProvider tenantProvider, ITenantContext tenantContext, TokenService tokenService, TenantDatabaseService dbs)
    {
        _dbs = dbs;
        _tenantService = tenantService;
        _loginService = loginService;
        _tenantProvider = tenantProvider;
        _tenantContext = tenantContext;
        _tokenService = tokenService;
    }

    private string CurrentUserName => (HttpContext.Items["LoginUser"] as LoginUser)?.User.UserName ?? "admin";

    /// <summary>目前有沒有啟用多租戶（沒啟用時租戶無法登入，頁面據此顯示提示）。</summary>
    [RequirePermission("system:tenant:list")]
    [HttpGet("status")]
    public IActionResult Status() => Ok(AjaxResult.Success(new { enabled = _loginService.IsTenantEnabled, dedicatedDatabase = _dbs.DedicatedAllowed, hasTemplate = _dbs.Template is not null }));

    [RequirePermission("system:tenant:list")]
    [HttpGet("list")]
    public async Task<IActionResult> List([FromQuery] string? tenantCode, [FromQuery] string? tenantName, [FromQuery] string? status, [FromQuery] PageQuery page)
        => Ok(await _tenantService.SelectTenantPageAsync(tenantCode, tenantName, status, page));

    [RequirePermission("system:tenant:query")]
    [HttpGet("{tenantId:long}")]
    public async Task<IActionResult> GetInfo(long tenantId)
        => Ok(AjaxResult.Success(await _tenantService.SelectTenantByIdAsync(tenantId)));

    /// <summary>
    /// 平台超級管理員「進入」租戶：之後的請求看到、改到的都是該租戶的資料，直到離開或登出。
    /// 只有平台（預設租戶）的超級管理員可以；進入期間寫入的資料屬於該租戶，操作日誌也記在該租戶裡，租戶看得到。
    /// </summary>
    [RequirePermission("system:tenant:list")]
    [Log(Title = "租戶管理", BusinessType = BusinessType.Other)]
    [HttpPost("enter/{tenantId:long}")]
    public async Task<IActionResult> Enter(long tenantId)
    {
        var loginUser = HttpContext.Items["LoginUser"] as LoginUser;
        if (loginUser is null) return Ok(AjaxResult.Error(401, "未登入"));
        if (!_loginService.IsTenantEnabled) return Ok(AjaxResult.Error("尚未啟用多租戶（Tenant:Enabled），無法進入租戶"));
        if (!SecurityUtils.IsAdmin(loginUser.UserId) || loginUser.TenantId != TenantConstants.DefaultTenantId)
            return Ok(AjaxResult.Error(403, "只有平台的超級管理員可以進入其他租戶"));
        if (tenantId == loginUser.TenantId) return await Leave();

        var tenant = await _tenantProvider.FindByIdAsync(tenantId);
        if (tenant is null) return Ok(AjaxResult.Error("租戶不存在"));
        if (!tenant.IsUsable(DateTime.UtcNow)) return Ok(AjaxResult.Error("租戶已停用或到期，請先啟用或延長到期時間再進入"));

        loginUser.ActingTenantId = tenantId;
        await _tokenService.RefreshTokenAsync(loginUser);
        return Ok(AjaxResult.Success(new { tenantId = tenant.TenantId, tenantCode = tenant.TenantCode, tenantName = tenant.TenantName }));
    }

    /// <summary>離開目前進入的租戶，回到平台自己的資料。</summary>
    [HttpPost("leave")]
    public async Task<IActionResult> Leave()
    {
        var loginUser = HttpContext.Items["LoginUser"] as LoginUser;
        if (loginUser is null) return Ok(AjaxResult.Error(401, "未登入"));
        loginUser.ActingTenantId = null;
        await _tokenService.RefreshTokenAsync(loginUser);
        return Ok(AjaxResult.Success());
    }

    [RequirePermission("system:tenant:add")]
    [Log(Title = "租戶管理", BusinessType = BusinessType.Insert)]
    [HttpPost]
    public async Task<IActionResult> Add([FromBody] TenantCreateRequest body)
    {
        await _tenantService.InsertTenantAsync(body, CurrentUserName);
        return Ok(AjaxResult.Success());
    }

    [RequirePermission("system:tenant:edit")]
    [Log(Title = "租戶管理", BusinessType = BusinessType.Update)]
    [HttpPut]
    public async Task<IActionResult> Edit([FromBody] TenantEditBody body)
    {
        await _tenantService.UpdateTenantAsync(body.TenantId, body.TenantName, body.ExpireTime, body.Remark, CurrentUserName);
        return Ok(AjaxResult.Success());
    }

    /// <summary>替租戶的專屬資料庫補上新版新增的資料表與欄位（平常啟動時會自動做；這裡用於啟動時失敗後重試）。</summary>
    [RequirePermission("system:tenant:edit")]
    [Log(Title = "租戶管理", BusinessType = BusinessType.Update)]
    [HttpPost("{tenantId:long}/upgrade")]
    public async Task<IActionResult> UpgradeDatabase(long tenantId)
    {
        if (!_dbs.DedicatedIds.Contains(tenantId)) return Ok(AjaxResult.Error("這個租戶沒有使用專屬資料庫"));
        await _dbs.UpgradeAsync(tenantId);
        return Ok(AjaxResult.Success());
    }

    [RequirePermission("system:tenant:edit")]
    [Log(Title = "租戶管理", BusinessType = BusinessType.Update)]
    [HttpPut("changeStatus")]
    public async Task<IActionResult> ChangeStatus([FromBody] TenantStatusBody body)
    {
        await _tenantService.ChangeStatusAsync(body.TenantId, body.Status, CurrentUserName);
        return Ok(AjaxResult.Success());
    }

    [RequirePermission("system:tenant:resetPwd")]
    [Log(Title = "租戶管理", BusinessType = BusinessType.Update)]
    [HttpPut("resetPwd")]
    public async Task<IActionResult> ResetPwd([FromBody] TenantResetPwdBody body)
    {
        await _tenantService.ResetUserPasswordAsync(body.TenantId, body.UserName, body.Password);
        return Ok(AjaxResult.Success());
    }

    [RequirePermission("system:tenant:remove")]
    [Log(Title = "租戶管理", BusinessType = BusinessType.Delete)]
    [HttpDelete("{tenantId:long}")]
    public async Task<IActionResult> Remove(long tenantId)
    {
        await _tenantService.DeleteTenantAsync(tenantId);
        return Ok(AjaxResult.Success());
    }
}
