using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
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
[Route("system/config")]
public class SysConfigController : ControllerBase
{
    private readonly SysConfigService _configService;
    public SysConfigController(SysConfigService configService) => _configService = configService;
    private string CurrentUserName => (HttpContext.Items["LoginUser"] as LoginUser)?.User.UserName ?? "admin";

    [RequirePermission("system:config:list")]
    [HttpGet("list")]
    public async Task<IActionResult> List([FromQuery] SysConfig config, [FromQuery] PageQuery page)
        => Ok(await _configService.SelectConfigPageAsync(config, page));

    [RequirePermission("system:config:query")]
    [HttpGet("{configId:int}")]
    public async Task<IActionResult> GetInfo(int configId)
        => Ok(AjaxResult.Success(await _configService.SelectConfigByIdAsync(configId)));

    [HttpGet("configKey/{configKey}")]
    public async Task<IActionResult> GetConfigKey(string configKey)
        => Ok(AjaxResult.Success(msg: await _configService.SelectConfigByKeyAsync(configKey)));

    [RequirePermission("system:config:add")]
    [Log(Title = "參數管理", BusinessType = BusinessType.Insert)]
    [HttpPost]
    public async Task<IActionResult> Add([FromBody] SysConfig config)
    {
        if (!await _configService.CheckConfigKeyUniqueAsync(config))
            return Ok(AjaxResult.Error($"新增參數「{config.ConfigName}」失敗，參數鍵名已存在"));
        config.CreateBy = CurrentUserName;
        await _configService.InsertConfigAsync(config);
        return Ok(AjaxResult.Success());
    }

    [RequirePermission("system:config:edit")]
    [Log(Title = "參數管理", BusinessType = BusinessType.Update)]
    [HttpPut]
    public async Task<IActionResult> Edit([FromBody] SysConfig config)
    {
        if (!await _configService.CheckConfigKeyUniqueAsync(config))
            return Ok(AjaxResult.Error($"修改參數「{config.ConfigName}」失敗，參數鍵名已存在"));
        config.UpdateBy = CurrentUserName;
        await _configService.UpdateConfigAsync(config);
        return Ok(AjaxResult.Success());
    }

    [RequirePermission("system:config:remove")]
    [Log(Title = "參數管理", BusinessType = BusinessType.Delete)]
    [HttpDelete("{configIds}")]
    public async Task<IActionResult> Remove(string configIds)
    {
        var ids = configIds.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(int.Parse).ToArray();
        await _configService.DeleteConfigByIdsAsync(ids);
        return Ok(AjaxResult.Success());
    }

    [RequirePermission("system:config:remove")]
    [HttpDelete("refreshCache")]
    public async Task<IActionResult> RefreshCache()
    {
        await _configService.RefreshConfigCacheAsync();
        return Ok(AjaxResult.Success());
    }
}

[Authorize]
[ApiController]
[Route("system/notice")]
public class SysNoticeController : ControllerBase
{
    private readonly SysNoticeService _noticeService;
    public SysNoticeController(SysNoticeService noticeService) => _noticeService = noticeService;
    private string CurrentUserName => (HttpContext.Items["LoginUser"] as LoginUser)?.User.UserName ?? "admin";

    [RequirePermission("system:notice:list")]
    [HttpGet("list")]
    public async Task<IActionResult> List([FromQuery] SysNotice notice, [FromQuery] PageQuery page)
        => Ok(await _noticeService.SelectNoticePageAsync(notice, page));

    private long CurrentUserId => (HttpContext.Items["LoginUser"] as LoginUser)?.UserId ?? 0;

    [HttpGet("listTop")]
    public async Task<IActionResult> ListTop()
    {
        var (items, unread) = await _noticeService.SelectTopNoticesAsync(CurrentUserId);
        var ajax = AjaxResult.Success(items);
        ajax["unreadCount"] = unread;
        return Ok(ajax);
    }

    [HttpPost("markRead")]
    public async Task<IActionResult> MarkRead([FromQuery] int noticeId)
    {
        await _noticeService.MarkReadAsync(CurrentUserId, noticeId);
        return Ok(AjaxResult.Success());
    }

    [HttpPost("markReadAll")]
    public async Task<IActionResult> MarkReadAll([FromQuery] string? ids)
    {
        var list = (ids ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(int.Parse).ToArray();
        if (list.Length > 0) await _noticeService.MarkReadAsync(CurrentUserId, list);
        return Ok(AjaxResult.Success());
    }

    [RequirePermission("system:notice:list")]
    [HttpGet("readUsers/list")]
    public async Task<IActionResult> ReadUsers([FromQuery] int noticeId, [FromQuery] string? searchValue, [FromQuery] PageQuery page)
        => Ok(await _noticeService.SelectReadUsersAsync(noticeId, searchValue, page));

    [RequirePermission("system:notice:query")]
    [HttpGet("{noticeId:int}")]
    public async Task<IActionResult> GetInfo(int noticeId)
        => Ok(AjaxResult.Success(await _noticeService.SelectNoticeByIdAsync(noticeId)));

    [RequirePermission("system:notice:add")]
    [Log(Title = "通知公告", BusinessType = BusinessType.Insert)]
    [HttpPost]
    public async Task<IActionResult> Add([FromBody] SysNotice notice)
    {
        notice.CreateBy = CurrentUserName;
        await _noticeService.InsertNoticeAsync(notice);
        return Ok(AjaxResult.Success());
    }

    [RequirePermission("system:notice:edit")]
    [Log(Title = "通知公告", BusinessType = BusinessType.Update)]
    [HttpPut]
    public async Task<IActionResult> Edit([FromBody] SysNotice notice)
    {
        notice.UpdateBy = CurrentUserName;
        await _noticeService.UpdateNoticeAsync(notice);
        return Ok(AjaxResult.Success());
    }

    [RequirePermission("system:notice:remove")]
    [Log(Title = "通知公告", BusinessType = BusinessType.Delete)]
    [HttpDelete("{noticeIds}")]
    public async Task<IActionResult> Remove(string noticeIds)
    {
        var ids = noticeIds.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(int.Parse).ToArray();
        await _noticeService.DeleteNoticeByIdsAsync(ids);
        return Ok(AjaxResult.Success());
    }
}

[Authorize]
[ApiController]
[Route("system/user/profile")]
public class SysProfileController : ControllerBase
{
    private readonly SysUserService _userService;
    private readonly TokenService _tokenService;

    private readonly IWebHostEnvironment _env;
    private readonly IConfiguration _config;

    public SysProfileController(SysUserService userService, TokenService tokenService, IWebHostEnvironment env, IConfiguration config)
    {
        _userService = userService;
        _tokenService = tokenService;
        _env = env;
        _config = config;
    }

    [HttpGet]
    public async Task<IActionResult> Profile()
    {
        var loginUser = HttpContext.Items["LoginUser"] as LoginUser;
        if (loginUser is null) return Ok(AjaxResult.Error(401, "未登入"));
        var user = await _userService.SelectUserByIdAsync(loginUser.UserId);
        var ajax = AjaxResult.Success(user);
        ajax["roleGroup"] = string.Join(",", user?.Roles.Select(r => r.RoleName) ?? Array.Empty<string>());
        ajax["postGroup"] = "";
        return Ok(ajax);
    }

    [Log(Title = "個人資訊", BusinessType = BusinessType.Update)]
    [HttpPut]
    public async Task<IActionResult> UpdateProfile([FromBody] SysUser user)
    {
        var loginUser = HttpContext.Items["LoginUser"] as LoginUser;
        if (loginUser is null) return Ok(AjaxResult.Error(401, "未登入"));
        user.UserId = loginUser.UserId;
        await _userService.UpdateUserProfileAsync(user);
        loginUser.User.NickName = user.NickName;
        loginUser.User.Phonenumber = user.Phonenumber;
        loginUser.User.Email = user.Email;
        loginUser.User.Sex = user.Sex;
        await _tokenService.RefreshTokenAsync(loginUser);
        return Ok(AjaxResult.Success());
    }

    private static readonly string[] AvatarExts = [".png", ".jpg", ".jpeg", ".gif", ".webp"];

    [Log(Title = "使用者頭像", BusinessType = BusinessType.Update)]
    [HttpPost("avatar")]
    [RequestSizeLimit(3 * 1024 * 1024)]
    public async Task<IActionResult> Avatar(IFormFile? avatarfile)
    {
        var loginUser = HttpContext.Items["LoginUser"] as LoginUser;
        if (loginUser is null) return Ok(AjaxResult.Error(401, "未登入"));
        if (avatarfile is null || avatarfile.Length == 0) return Ok(AjaxResult.Error("上傳圖片異常，請聯絡管理員"));
        if (avatarfile.Length > 2 * 1024 * 1024) return Ok(AjaxResult.Error("頭像檔案大小不可超過 2MB"));
        var ext = Path.GetExtension(avatarfile.FileName).ToLowerInvariant();
        if (!AvatarExts.Contains(ext)) return Ok(AjaxResult.Error("僅支援 png、jpg、jpeg、gif、webp 圖片格式"));

        var root = _config["Upload:Root"] is { Length: > 0 } up ? Path.GetFullPath(up) : Path.Combine(_env.ContentRootPath, "uploads");
        var dir = Path.Combine(root, "avatar");
        Directory.CreateDirectory(dir);
        var name = $"{loginUser.UserId}_{Guid.NewGuid():N}{ext}";
        await using (var fs = global::System.IO.File.Create(Path.Combine(dir, name)))
            await avatarfile.CopyToAsync(fs);

        var url = "/profile/avatar/" + name;
        await _userService.UpdateUserAvatarAsync(loginUser.UserId, url);
        loginUser.User.Avatar = url;
        await _tokenService.RefreshTokenAsync(loginUser);
        var ajax = AjaxResult.Success();
        ajax["imgUrl"] = url;
        return Ok(ajax);
    }

    [Log(Title = "個人資訊", BusinessType = BusinessType.Update)]
    [HttpPut("updatePwd")]
    public async Task<IActionResult> UpdatePwd([FromQuery] string oldPassword, [FromQuery] string newPassword)
    {
        var loginUser = HttpContext.Items["LoginUser"] as LoginUser;
        if (loginUser is null) return Ok(AjaxResult.Error(401, "未登入"));

        var dbUser = await _userService.SelectUserByUserNameAsync(loginUser.User.UserName);
        if (dbUser is null || !SecurityUtils.VerifyPassword(oldPassword, dbUser.Password ?? string.Empty))
            return Ok(AjaxResult.Error("修改密碼失敗，舊密碼錯誤"));

        if (SecurityUtils.VerifyPassword(newPassword, dbUser.Password ?? string.Empty))
            return Ok(AjaxResult.Error("新密碼不能與舊密碼相同"));

        await _userService.ResetPwdAsync(loginUser.UserId, newPassword, loginUser.User.UserName, bySelf: true);
        if (loginUser.PwdChangeRequired)
        {
            loginUser.PwdChangeRequired = false;           // 改完密碼就解除限制，不必重新登入
            await _tokenService.RefreshTokenAsync(loginUser);
        }
        return Ok(AjaxResult.Success());
    }
}
