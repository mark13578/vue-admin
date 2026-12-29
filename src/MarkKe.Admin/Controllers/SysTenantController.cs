using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MarkKe.Common.Core.Domain;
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

    public SysTenantController(SysTenantService tenantService, SysLoginService loginService)
    {
        _tenantService = tenantService;
        _loginService = loginService;
    }

    private string CurrentUserName => (HttpContext.Items["LoginUser"] as LoginUser)?.User.UserName ?? "admin";

    /// <summary>目前有沒有啟用多租戶（沒啟用時租戶無法登入，頁面據此顯示提示）。</summary>
    [RequirePermission("system:tenant:list")]
    [HttpGet("status")]
    public IActionResult Status() => Ok(AjaxResult.Success(new { enabled = _loginService.IsTenantEnabled }));

    [RequirePermission("system:tenant:list")]
    [HttpGet("list")]
    public async Task<IActionResult> List([FromQuery] string? tenantCode, [FromQuery] string? tenantName, [FromQuery] string? status, [FromQuery] PageQuery page)
        => Ok(await _tenantService.SelectTenantPageAsync(tenantCode, tenantName, status, page));

    [RequirePermission("system:tenant:query")]
    [HttpGet("{tenantId:long}")]
    public async Task<IActionResult> GetInfo(long tenantId)
        => Ok(AjaxResult.Success(await _tenantService.SelectTenantByIdAsync(tenantId)));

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
