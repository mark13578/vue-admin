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
[Route("system/dict/type")]
public class SysDictTypeController : ControllerBase
{
    private readonly SysDictService _dictService;
    public SysDictTypeController(SysDictService dictService) => _dictService = dictService;
    private string CurrentUserName => (HttpContext.Items["LoginUser"] as LoginUser)?.User.UserName ?? "admin";

    [RequirePermission("system:dict:list")]
    [HttpGet("list")]
    public async Task<IActionResult> List([FromQuery] SysDictType dictType, [FromQuery] PageQuery page)
        => Ok(await _dictService.SelectDictTypePageAsync(dictType, page));

    [RequirePermission("system:dict:query")]
    [HttpGet("{dictId:long}")]
    public async Task<IActionResult> GetInfo(long dictId)
        => Ok(AjaxResult.Success(await _dictService.SelectDictTypeByIdAsync(dictId)));

    [RequirePermission("system:dict:add")]
    [Log(Title = "字典類型", BusinessType = BusinessType.Insert)]
    [HttpPost]
    public async Task<IActionResult> Add([FromBody] SysDictType dict)
    {
        if (!await _dictService.CheckDictTypeUniqueAsync(dict))
            return Ok(AjaxResult.Error($"新增字典「{dict.DictName}」失敗，字典類型已存在"));
        dict.CreateBy = CurrentUserName;
        await _dictService.InsertDictTypeAsync(dict);
        return Ok(AjaxResult.Success());
    }

    [RequirePermission("system:dict:edit")]
    [Log(Title = "字典類型", BusinessType = BusinessType.Update)]
    [HttpPut]
    public async Task<IActionResult> Edit([FromBody] SysDictType dict)
    {
        if (!await _dictService.CheckDictTypeUniqueAsync(dict))
            return Ok(AjaxResult.Error($"修改字典「{dict.DictName}」失敗，字典類型已存在"));
        dict.UpdateBy = CurrentUserName;
        await _dictService.UpdateDictTypeAsync(dict);
        return Ok(AjaxResult.Success());
    }

    [RequirePermission("system:dict:remove")]
    [Log(Title = "字典類型", BusinessType = BusinessType.Delete)]
    [HttpDelete("{dictIds}")]
    public async Task<IActionResult> Remove(string dictIds)
    {
        var ids = dictIds.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(long.Parse).ToArray();
        await _dictService.DeleteDictTypeByIdsAsync(ids);
        return Ok(AjaxResult.Success());
    }

    [RequirePermission("system:dict:remove")]
    [HttpDelete("refreshCache")]
    public async Task<IActionResult> RefreshCache()
    {
        await _dictService.RefreshDictCacheAsync();
        return Ok(AjaxResult.Success());
    }

    [HttpGet("optionselect")]
    public async Task<IActionResult> OptionSelect()
        => Ok(AjaxResult.Success(await _dictService.SelectDictTypeAllAsync()));
}

[Authorize]
[ApiController]
[Route("system/dict/data")]
public class SysDictDataController : ControllerBase
{
    private readonly SysDictService _dictService;
    public SysDictDataController(SysDictService dictService) => _dictService = dictService;
    private string CurrentUserName => (HttpContext.Items["LoginUser"] as LoginUser)?.User.UserName ?? "admin";

    [RequirePermission("system:dict:list")]
    [HttpGet("list")]
    public async Task<IActionResult> List([FromQuery] SysDictData dictData, [FromQuery] PageQuery page)
        => Ok(await _dictService.SelectDictDataPageAsync(dictData, page));

    [RequirePermission("system:dict:query")]
    [HttpGet("{dictCode:long}")]
    public async Task<IActionResult> GetInfo(long dictCode)
        => Ok(AjaxResult.Success(await _dictService.SelectDictDataByIdAsync(dictCode)));

    [HttpGet("type/{dictType}")]
    public async Task<IActionResult> DictType(string dictType)
        => Ok(AjaxResult.Success(await _dictService.SelectDictDataByTypeAsync(dictType)));

    [RequirePermission("system:dict:add")]
    [Log(Title = "字典資料", BusinessType = BusinessType.Insert)]
    [HttpPost]
    public async Task<IActionResult> Add([FromBody] SysDictData dict)
    {
        dict.CreateBy = CurrentUserName;
        await _dictService.InsertDictDataAsync(dict);
        return Ok(AjaxResult.Success());
    }

    [RequirePermission("system:dict:edit")]
    [Log(Title = "字典資料", BusinessType = BusinessType.Update)]
    [HttpPut]
    public async Task<IActionResult> Edit([FromBody] SysDictData dict)
    {
        dict.UpdateBy = CurrentUserName;
        await _dictService.UpdateDictDataAsync(dict);
        return Ok(AjaxResult.Success());
    }

    [RequirePermission("system:dict:remove")]
    [Log(Title = "字典資料", BusinessType = BusinessType.Delete)]
    [HttpDelete("{dictCodes}")]
    public async Task<IActionResult> Remove(string dictCodes)
    {
        var ids = dictCodes.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(long.Parse).ToArray();
        await _dictService.DeleteDictDataByIdsAsync(ids);
        return Ok(AjaxResult.Success());
    }
}
