using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MiniExcelLibs;
using MarkKe.Common.Core.Domain;
using MarkKe.Common.Core.Page;
using MarkKe.Common.Utils;
using MarkKe.Data.Entities;
using MarkKe.Framework.Aspect;
using MarkKe.Framework.Security;
using MarkKe.System.Services;

namespace MarkKe.Admin.Controllers;

[Authorize]
[ApiController]
[Route("system/user")]
public class SysUserController : ControllerBase
{
    private readonly SysUserService _userService;
    private readonly SysRoleService _roleService;
    private readonly SysPostService _postService;
    private readonly SysDeptService _deptService;

    public SysUserController(
        SysUserService userService,
        SysRoleService roleService,
        SysPostService postService,
        SysDeptService deptService)
    {
        _userService = userService;
        _roleService = roleService;
        _postService = postService;
        _deptService = deptService;
    }

    private string CurrentUserName => (HttpContext.Items["LoginUser"] as LoginUser)?.User.UserName ?? "admin";

    [RequirePermission("system:user:list")]
    [HttpGet("list")]
    public async Task<IActionResult> List([FromQuery] SysUser user, [FromQuery] PageQuery page)
        => Ok(await _userService.SelectUserPageAsync(user, page));

    [RequirePermission("system:user:query")]
    [HttpGet("{userId:long?}")]
    public async Task<IActionResult> GetInfo(long? userId)
    {
        var ajax = AjaxResult.Success();
        var roles = await _roleService.SelectRoleAllAsync();
        ajax["roles"] = SecurityUtils.IsAdmin(userId) ? roles : roles.Where(r => !r.Admin).ToList();
        ajax["posts"] = await _postService.SelectPostAllAsync();

        if (userId.HasValue && userId.Value > 0)
        {
            var sysUser = await _userService.SelectUserByIdAsync(userId.Value);
            ajax["data"] = sysUser;
            ajax["postIds"] = sysUser?.PostIds ?? Array.Empty<long>();
            ajax["roleIds"] = sysUser?.RoleIds ?? Array.Empty<long>();
        }
        return Ok(ajax);
    }

    [RequirePermission("system:user:add")]
    [Log(Title = "使用者管理", BusinessType = BusinessType.Insert)]
    [HttpPost]
    public async Task<IActionResult> Add([FromBody] SysUser user)
    {
        if (!await _userService.CheckUserNameUniqueAsync(user))
            return Ok(AjaxResult.Error($"新增使用者「{user.UserName}」失敗，登入帳號已存在"));
        if (!await _userService.CheckPhoneUniqueAsync(user))
            return Ok(AjaxResult.Error($"新增使用者「{user.UserName}」失敗，手機號碼已存在"));
        if (!await _userService.CheckEmailUniqueAsync(user))
            return Ok(AjaxResult.Error($"新增使用者「{user.UserName}」失敗，電子郵件已存在"));

        user.CreateBy = CurrentUserName;
        await _userService.InsertUserAsync(user);
        return Ok(AjaxResult.Success());
    }

    [RequirePermission("system:user:edit")]
    [Log(Title = "使用者管理", BusinessType = BusinessType.Update)]
    [HttpPut]
    public async Task<IActionResult> Edit([FromBody] SysUser user)
    {
        if (SecurityUtils.IsAdmin(user.UserId))
            return Ok(AjaxResult.Error("不允許操作超級管理員"));
        if (!await _userService.CheckUserNameUniqueAsync(user))
            return Ok(AjaxResult.Error($"修改使用者「{user.UserName}」失敗，登入帳號已存在"));

        user.UpdateBy = CurrentUserName;
        await _userService.UpdateUserAsync(user);
        return Ok(AjaxResult.Success());
    }

    [RequirePermission("system:user:remove")]
    [Log(Title = "使用者管理", BusinessType = BusinessType.Delete)]
    [HttpDelete("{userIds}")]
    public async Task<IActionResult> Remove(string userIds)
    {
        var ids = userIds.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(long.Parse).ToArray();
        await _userService.DeleteUserByIdsAsync(ids);
        return Ok(AjaxResult.Success());
    }

    [RequirePermission("system:user:resetPwd")]
    [Log(Title = "使用者管理", BusinessType = BusinessType.Update)]
    [HttpPut("resetPwd")]
    public async Task<IActionResult> ResetPwd([FromBody] SysUser user)
    {
        if (SecurityUtils.IsAdmin(user.UserId))
            return Ok(AjaxResult.Error("不允許重設超級管理員密碼"));
        await _userService.ResetPwdAsync(user.UserId, user.Password ?? "123456", CurrentUserName);
        return Ok(AjaxResult.Success());
    }

    [RequirePermission("system:user:edit")]
    [Log(Title = "使用者管理", BusinessType = BusinessType.Update)]
    [HttpPut("changeStatus")]
    public async Task<IActionResult> ChangeStatus([FromBody] SysUser user)
    {
        if (SecurityUtils.IsAdmin(user.UserId))
            return Ok(AjaxResult.Error("不允許停用超級管理員"));
        await _userService.UpdateUserStatusAsync(user.UserId, user.Status, CurrentUserName);
        return Ok(AjaxResult.Success());
    }

    [RequirePermission("system:user:query")]
    [HttpGet("authRole/{userId:long}")]
    public async Task<IActionResult> AuthRole(long userId)
    {
        var user = await _userService.SelectUserByIdAsync(userId);
        var roles = await _roleService.SelectRolesByUserIdAsync(userId);
        var ajax = AjaxResult.Success();
        ajax["user"] = user;
        ajax["roles"] = SecurityUtils.IsAdmin(userId) ? roles : roles.Where(r => !r.Admin).ToList();
        return Ok(ajax);
    }

    [RequirePermission("system:user:edit")]
    [Log(Title = "使用者管理", BusinessType = BusinessType.Grant)]
    [HttpPut("authRole")]
    public async Task<IActionResult> InsertAuthRole([FromQuery] long userId, [FromQuery] string? roleIds)
    {
        var ids = string.IsNullOrWhiteSpace(roleIds)
            ? Array.Empty<long>()
            : roleIds.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(long.Parse).ToArray();
        await _userService.InsertUserAuthAsync(userId, ids);
        return Ok(AjaxResult.Success());
    }

    [RequirePermission("system:user:list")]
    [HttpGet("deptTree")]
    public async Task<IActionResult> DeptTree([FromQuery] SysDept dept)
        => Ok(AjaxResult.Success(await _deptService.SelectDeptTreeListAsync(dept)));

    [RequirePermission("system:user:export")]
    [Log(Title = "使用者管理", BusinessType = BusinessType.Export)]
    [HttpPost("export")]
    public async Task<IActionResult> Export([FromForm] SysUser user)
    {
        var data = await _userService.SelectUserPageAsync(user, new PageQuery { PageNum = 1, PageSize = 10000 });
        var ms = new MemoryStream();
        await ms.SaveAsAsync(data.Rows ?? Array.Empty<object>());
        ms.Position = 0;
        return File(ms, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", "users.xlsx");
    }
}
