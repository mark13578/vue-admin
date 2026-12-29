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
[Route("system/post")]
public class SysPostController : ControllerBase
{
    private readonly SysPostService _postService;

    public SysPostController(SysPostService postService) => _postService = postService;
    private string CurrentUserName => (HttpContext.Items["LoginUser"] as LoginUser)?.User.UserName ?? "admin";

    [RequirePermission("system:post:list")]
    [HttpGet("list")]
    public async Task<IActionResult> List([FromQuery] SysPost post, [FromQuery] PageQuery page)
        => Ok(await _postService.SelectPostPageAsync(post, page));

    [RequirePermission("system:post:query")]
    [HttpGet("{postId:long}")]
    public async Task<IActionResult> GetInfo(long postId)
        => Ok(AjaxResult.Success(await _postService.SelectPostByIdAsync(postId)));

    [RequirePermission("system:post:add")]
    [Log(Title = "職位管理", BusinessType = BusinessType.Insert)]
    [HttpPost]
    public async Task<IActionResult> Add([FromBody] SysPost post)
    {
        if (!await _postService.CheckPostNameUniqueAsync(post))
            return Ok(AjaxResult.Error($"新增職位「{post.PostName}」失敗，職位名稱已存在"));
        if (!await _postService.CheckPostCodeUniqueAsync(post))
            return Ok(AjaxResult.Error($"新增職位「{post.PostName}」失敗，職位編碼已存在"));
        post.CreateBy = CurrentUserName;
        await _postService.InsertPostAsync(post);
        return Ok(AjaxResult.Success());
    }

    [RequirePermission("system:post:edit")]
    [Log(Title = "職位管理", BusinessType = BusinessType.Update)]
    [HttpPut]
    public async Task<IActionResult> Edit([FromBody] SysPost post)
    {
        if (!await _postService.CheckPostNameUniqueAsync(post))
            return Ok(AjaxResult.Error($"修改職位「{post.PostName}」失敗，職位名稱已存在"));
        if (!await _postService.CheckPostCodeUniqueAsync(post))
            return Ok(AjaxResult.Error($"修改職位「{post.PostName}」失敗，職位編碼已存在"));
        post.UpdateBy = CurrentUserName;
        await _postService.UpdatePostAsync(post);
        return Ok(AjaxResult.Success());
    }

    [RequirePermission("system:post:remove")]
    [Log(Title = "職位管理", BusinessType = BusinessType.Delete)]
    [HttpDelete("{postIds}")]
    public async Task<IActionResult> Remove(string postIds)
    {
        var ids = postIds.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(long.Parse).ToArray();
        await _postService.DeletePostByIdsAsync(ids);
        return Ok(AjaxResult.Success());
    }

    [HttpGet("optionselect")]
    public async Task<IActionResult> OptionSelect()
        => Ok(AjaxResult.Success(await _postService.SelectPostAllAsync()));
}
