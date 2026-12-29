using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MarkKe.Common.Core.Domain;
using MarkKe.Common.Core.Page;
using MarkKe.Data.Entities;
using MarkKe.Framework.Aspect;
using MarkKe.Framework.Security;
using MarkKe.System.Services;

namespace MarkKe.Admin.Controllers;

[Authorize]
[ApiController]
[Route("system/role")]
public class SysRoleController : ControllerBase
{
    private readonly SysRoleService _roleService;
    private readonly SysDeptService _deptService;

    public SysRoleController(SysRoleService roleService, SysDeptService deptService)
    {
        _roleService = roleService;
        _deptService = deptService;
    }

    private string CurrentUserName => (HttpContext.Items["LoginUser"] as LoginUser)?.User.UserName ?? "admin";

    [RequirePermission("system:role:list")]
    [HttpGet("list")]
    public async Task<IActionResult> List([FromQuery] SysRole role, [FromQuery] PageQuery page)
        => Ok(await _roleService.SelectRolePageAsync(role, page));

    [RequirePermission("system:role:query")]
    [HttpGet("{roleId:long}")]
    public async Task<IActionResult> GetInfo(long roleId)
        => Ok(AjaxResult.Success(await _roleService.SelectRoleByIdAsync(roleId)));

    [RequirePermission("system:role:add")]
    [Log(Title = "角色管理", BusinessType = BusinessType.Insert)]
    [HttpPost]
    public async Task<IActionResult> Add([FromBody] SysRole role)
    {
        if (!await _roleService.CheckRoleNameUniqueAsync(role))
            return Ok(AjaxResult.Error($"新增角色「{role.RoleName}」失敗，角色名稱已存在"));
        if (!await _roleService.CheckRoleKeyUniqueAsync(role))
            return Ok(AjaxResult.Error($"新增角色「{role.RoleName}」失敗，角色權限字串已存在"));
        role.CreateBy = CurrentUserName;
        await _roleService.InsertRoleAsync(role);
        return Ok(AjaxResult.Success());
    }

    [RequirePermission("system:role:edit")]
    [Log(Title = "角色管理", BusinessType = BusinessType.Update)]
    [HttpPut]
    public async Task<IActionResult> Edit([FromBody] SysRole role)
    {
        if (!await _roleService.CheckRoleNameUniqueAsync(role))
            return Ok(AjaxResult.Error($"修改角色「{role.RoleName}」失敗，角色名稱已存在"));
        if (!await _roleService.CheckRoleKeyUniqueAsync(role))
            return Ok(AjaxResult.Error($"修改角色「{role.RoleName}」失敗，角色權限字串已存在"));
        role.UpdateBy = CurrentUserName;
        await _roleService.UpdateRoleAsync(role);
        return Ok(AjaxResult.Success());
    }

    [RequirePermission("system:role:edit")]
    [Log(Title = "角色管理", BusinessType = BusinessType.Update)]
    [HttpPut("dataScope")]
    public async Task<IActionResult> DataScope([FromBody] SysRole role)
    {
        role.UpdateBy = CurrentUserName;
        await _roleService.AuthDataScopeAsync(role);
        return Ok(AjaxResult.Success());
    }

    [RequirePermission("system:role:edit")]
    [Log(Title = "角色管理", BusinessType = BusinessType.Update)]
    [HttpPut("changeStatus")]
    public async Task<IActionResult> ChangeStatus([FromBody] SysRole role)
    {
        await _roleService.UpdateRoleStatusAsync(role.RoleId, role.Status, CurrentUserName);
        return Ok(AjaxResult.Success());
    }

    [RequirePermission("system:role:remove")]
    [Log(Title = "角色管理", BusinessType = BusinessType.Delete)]
    [HttpDelete("{roleIds}")]
    public async Task<IActionResult> Remove(string roleIds)
    {
        var ids = roleIds.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(long.Parse).ToArray();
        await _roleService.DeleteRoleByIdsAsync(ids);
        return Ok(AjaxResult.Success());
    }

    [RequirePermission("system:role:query")]
    [HttpGet("optionselect")]
    public async Task<IActionResult> OptionSelect()
        => Ok(AjaxResult.Success(await _roleService.SelectRoleAllAsync()));

    [RequirePermission("system:role:list")]
    [HttpGet("authUser/allocatedList")]
    public async Task<IActionResult> AllocatedList([FromQuery] long roleId, [FromQuery] string? userName, [FromQuery] string? phonenumber, [FromQuery] PageQuery page)
        => Ok(await _roleService.SelectAllocatedListAsync(roleId, userName, phonenumber, page));

    [RequirePermission("system:role:list")]
    [HttpGet("authUser/unallocatedList")]
    public async Task<IActionResult> UnallocatedList([FromQuery] long roleId, [FromQuery] string? userName, [FromQuery] string? phonenumber, [FromQuery] PageQuery page)
        => Ok(await _roleService.SelectUnallocatedListAsync(roleId, userName, phonenumber, page));

    [RequirePermission("system:role:edit")]
    [HttpPut("authUser/cancel")]
    public async Task<IActionResult> CancelAuthUser([FromBody] SysUserRole userRole)
    {
        await _roleService.DeleteAuthUserAsync(userRole.RoleId, userRole.UserId);
        return Ok(AjaxResult.Success());
    }

    [RequirePermission("system:role:edit")]
    [HttpPut("authUser/cancelAll")]
    public async Task<IActionResult> CancelAuthUserAll([FromQuery] long roleId, [FromQuery] string userIds)
    {
        var ids = userIds.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(long.Parse).ToArray();
        await _roleService.DeleteAuthUsersAsync(roleId, ids);
        return Ok(AjaxResult.Success());
    }

    [RequirePermission("system:role:edit")]
    [HttpPut("authUser/selectAll")]
    public async Task<IActionResult> SelectAuthUserAll([FromQuery] long roleId, [FromQuery] string userIds)
    {
        var ids = userIds.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(long.Parse).ToArray();
        await _roleService.InsertAuthUsersAsync(roleId, ids);
        return Ok(AjaxResult.Success());
    }

    [RequirePermission("system:role:query")]
    [HttpGet("deptTree/{roleId:long}")]
    public async Task<IActionResult> DeptTree(long roleId)
    {
        var ajax = AjaxResult.Success();
        ajax["checkedKeys"] = await _deptService.SelectDeptListByRoleIdAsync(roleId);
        ajax["depts"] = await _deptService.SelectDeptTreeListAsync(new SysDept());
        return Ok(ajax);
    }
}
