using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MarkKe.Common.Core.Domain;
using MarkKe.Data.Entities;
using MarkKe.Framework.Aspect;
using MarkKe.Framework.Security;
using MarkKe.System.Services;

namespace MarkKe.Admin.Controllers;

[Authorize]
[ApiController]
[Route("system/menu")]
public class SysMenuController : ControllerBase
{
    private readonly SysMenuService _menuService;

    public SysMenuController(SysMenuService menuService) => _menuService = menuService;

    private LoginUser? CurrentUser => HttpContext.Items["LoginUser"] as LoginUser;

    [RequirePermission("system:menu:list")]
    [HttpGet("list")]
    public async Task<IActionResult> List([FromQuery] SysMenu menu)
        => Ok(AjaxResult.Success(await _menuService.SelectMenuListAsync(menu, CurrentUser?.UserId ?? 1)));

    [RequirePermission("system:menu:query")]
    [HttpGet("{menuId:long}")]
    public async Task<IActionResult> GetInfo(long menuId)
        => Ok(AjaxResult.Success(await _menuService.SelectMenuByIdAsync(menuId)));

    [HttpGet("treeselect")]
    public async Task<IActionResult> Treeselect([FromQuery] SysMenu menu)
    {
        var menus = await _menuService.SelectMenuListAsync(menu, CurrentUser?.UserId ?? 1);
        return Ok(AjaxResult.Success(_menuService.BuildMenuTreeSelect(menus)));
    }

    [HttpGet("roleMenuTreeselect/{roleId:long}")]
    public async Task<IActionResult> RoleMenuTreeselect(long roleId)
    {
        var menus = await _menuService.SelectMenuListAsync(new SysMenu(), CurrentUser?.UserId ?? 1);
        var ajax = AjaxResult.Success();
        ajax["checkedKeys"] = await _menuService.SelectMenuListByRoleIdAsync(roleId);
        ajax["menus"] = _menuService.BuildMenuTreeSelect(menus);
        return Ok(ajax);
    }

    [RequirePermission("system:menu:add")]
    [Log(Title = "選單管理", BusinessType = BusinessType.Insert)]
    [HttpPost]
    public async Task<IActionResult> Add([FromBody] SysMenu menu)
    {
        if (!await _menuService.CheckMenuNameUniqueAsync(menu))
            return Ok(AjaxResult.Error($"新增選單「{menu.MenuName}」失敗，選單名稱已存在"));
        menu.CreateBy = CurrentUser?.User.UserName ?? "admin";
        await _menuService.InsertMenuAsync(menu);
        return Ok(AjaxResult.Success());
    }

    [RequirePermission("system:menu:edit")]
    [Log(Title = "選單管理", BusinessType = BusinessType.Update)]
    [HttpPut]
    public async Task<IActionResult> Edit([FromBody] SysMenu menu)
    {
        if (!await _menuService.CheckMenuNameUniqueAsync(menu))
            return Ok(AjaxResult.Error($"修改選單「{menu.MenuName}」失敗，選單名稱已存在"));
        if (menu.MenuId == menu.ParentId)
            return Ok(AjaxResult.Error("上級選單不能選擇自己"));
        menu.UpdateBy = CurrentUser?.User.UserName ?? "admin";
        await _menuService.UpdateMenuAsync(menu);
        return Ok(AjaxResult.Success());
    }

    [RequirePermission("system:menu:edit")]
    [Log(Title = "選單管理", BusinessType = BusinessType.Update)]
    [HttpPut("updateSort")]
    public async Task<IActionResult> UpdateSort([FromBody] UpdateMenuSortRequest req)
    {
        long[] ids = ParseLongs(req.MenuIds);
        int[] orders = ParseLongs(req.OrderNums).Select(x => (int)x).ToArray();
        await _menuService.UpdateSortAsync(ids, orders);
        return Ok(AjaxResult.Success());
    }

    private static long[] ParseLongs(string? csv) =>
        (csv ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(long.Parse).ToArray();

    [RequirePermission("system:menu:remove")]
    [Log(Title = "選單管理", BusinessType = BusinessType.Delete)]
    [HttpDelete("{menuId:long}")]
    public async Task<IActionResult> Remove(long menuId)
    {
        if (await _menuService.HasChildByMenuIdAsync(menuId))
            return Ok(AjaxResult.Warn("存在子選單，不允許刪除"));
        if (await _menuService.CheckMenuExistRoleAsync(menuId))
            return Ok(AjaxResult.Warn("選單已指派給角色，不允許刪除"));
        await _menuService.DeleteMenuByIdAsync(menuId);
        return Ok(AjaxResult.Success());
    }
}

public class UpdateMenuSortRequest
{
    public string? MenuIds { get; set; }
    public string? OrderNums { get; set; }
}
