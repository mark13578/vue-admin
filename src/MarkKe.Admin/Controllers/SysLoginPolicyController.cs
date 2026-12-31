using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MarkKe.Common.Abstractions;
using MarkKe.Common.Core.Domain;
using MarkKe.Common.Exceptions;
using MarkKe.Framework.Aspect;
using MarkKe.Framework.Security;
using MarkKe.Framework.Services;

namespace MarkKe.Admin.Controllers;

/// <summary>
/// 登入原則：驗證碼、自助註冊、密碼規則、初始密碼、密碼有效期、登入失敗鎖定。
/// 每個租戶各自一份，只能查看與修改自己租戶的（平台管理員「進入」租戶後則是該租戶的）。
/// </summary>
[Authorize]
[ApiController]
[Route("system/loginPolicy")]
public class SysLoginPolicyController : ControllerBase
{
    private readonly LoginPolicyService _policyService;

    public SysLoginPolicyController(LoginPolicyService policyService) => _policyService = policyService;

    private string CurrentUserName => (HttpContext.Items["LoginUser"] as LoginUser)?.User.UserName ?? string.Empty;

    [RequirePermission("system:loginPolicy:query")]
    [HttpGet]
    public async Task<IActionResult> Get()
    {
        var ajax = AjaxResult.Success();
        ajax["data"] = await _policyService.GetAsync();
        ajax["defaults"] = LoginPolicy.Default;       // 前端「恢復預設」用
        return Ok(ajax);
    }

    [RequirePermission("system:loginPolicy:edit")]
    [Log(Title = "登入原則", BusinessType = BusinessType.Update)]
    [HttpPut]
    public async Task<IActionResult> Update([FromBody] LoginPolicy policy)
    {
        try { await _policyService.SaveAsync(policy, CurrentUserName); }
        catch (ServiceException ex) { return Ok(AjaxResult.Error(ex.Message)); }
        return Ok(AjaxResult.Success());
    }
}
