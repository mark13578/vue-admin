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
[Route("system/dept")]
public class SysDeptController : ControllerBase
{
    private readonly SysDeptService _deptService;

    public SysDeptController(SysDeptService deptService) => _deptService = deptService;
    private string CurrentUserName => (HttpContext.Items["LoginUser"] as LoginUser)?.User.UserName ?? "admin";

    [RequirePermission("system:dept:list")]
    [HttpGet("list")]
    public async Task<IActionResult> List([FromQuery] SysDept dept)
        => Ok(AjaxResult.Success(await _deptService.SelectDeptListAsync(dept)));

    [RequirePermission("system:dept:list")]
    [HttpGet("list/exclude/{deptId:long}")]
    public async Task<IActionResult> ExcludeChild(long deptId)
    {
        var depts = await _deptService.SelectDeptListAsync(new SysDept());
        var filtered = depts.Where(d => d.DeptId != deptId && !d.Ancestors.Split(',').Contains(deptId.ToString())).ToList();
        return Ok(AjaxResult.Success(filtered));
    }

    [RequirePermission("system:dept:query")]
    [HttpGet("{deptId:long}")]
    public async Task<IActionResult> GetInfo(long deptId)
        => Ok(AjaxResult.Success(await _deptService.SelectDeptByIdAsync(deptId)));

    [RequirePermission("system:dept:add")]
    [Log(Title = "部門管理", BusinessType = BusinessType.Insert)]
    [HttpPost]
    public async Task<IActionResult> Add([FromBody] SysDept dept)
    {
        if (!await _deptService.CheckDeptNameUniqueAsync(dept))
            return Ok(AjaxResult.Error($"新增部門「{dept.DeptName}」失敗，部門名稱已存在"));
        dept.CreateBy = CurrentUserName;
        await _deptService.InsertDeptAsync(dept);
        return Ok(AjaxResult.Success());
    }

    [RequirePermission("system:dept:edit")]
    [Log(Title = "部門管理", BusinessType = BusinessType.Update)]
    [HttpPut]
    public async Task<IActionResult> Edit([FromBody] SysDept dept)
    {
        if (!await _deptService.CheckDeptNameUniqueAsync(dept))
            return Ok(AjaxResult.Error($"修改部門「{dept.DeptName}」失敗，部門名稱已存在"));
        if (dept.ParentId == dept.DeptId)
            return Ok(AjaxResult.Error("上級部門不能是自己"));
        dept.UpdateBy = CurrentUserName;
        await _deptService.UpdateDeptAsync(dept);
        return Ok(AjaxResult.Success());
    }

    [RequirePermission("system:dept:edit")]
    [Log(Title = "部門管理", BusinessType = BusinessType.Update)]
    [HttpPut("updateSort")]
    public async Task<IActionResult> UpdateSort([FromBody] UpdateDeptSortRequest req)
    {
        long[] ids = ParseLongs(req.DeptIds);
        int[] orders = ParseLongs(req.OrderNums).Select(x => (int)x).ToArray();
        await _deptService.UpdateSortAsync(ids, orders);
        return Ok(AjaxResult.Success());
    }

    private static long[] ParseLongs(string? csv) =>
        (csv ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(long.Parse).ToArray();

    [RequirePermission("system:dept:remove")]
    [Log(Title = "部門管理", BusinessType = BusinessType.Delete)]
    [HttpDelete("{deptId:long}")]
    public async Task<IActionResult> Remove(long deptId)
    {
        if (await _deptService.HasChildByDeptIdAsync(deptId))
            return Ok(AjaxResult.Warn("存在下級部門，不允許刪除"));
        if (await _deptService.CheckDeptExistUserAsync(deptId))
            return Ok(AjaxResult.Warn("部門存在使用者，不允許刪除"));
        await _deptService.DeleteDeptByIdAsync(deptId);
        return Ok(AjaxResult.Success());
    }
}

public class UpdateDeptSortRequest
{
    public string? DeptIds { get; set; }
    public string? OrderNums { get; set; }
}
