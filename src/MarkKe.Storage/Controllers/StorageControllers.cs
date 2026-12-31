using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using MarkKe.Common.Core.Domain;
using MarkKe.Common.Exceptions;
using MarkKe.Framework.Aspect;
using MarkKe.Framework.Security;

namespace MarkKe.Storage.Controllers;

[Authorize]
[ApiController]
[Route("storage")]
public class StorageController : ControllerBase
{
    private readonly StorageService _svc;
    private readonly IEnumerable<IFileAccessPolicy> _policies;
    public StorageController(StorageService svc, IEnumerable<IFileAccessPolicy> policies) { _svc = svc; _policies = policies; }
    private LoginUser Me => HttpContext.Items["LoginUser"] as LoginUser ?? throw new ServiceException("未登入");
    private IFileAccessPolicy? PolicyFor(string scope) => _policies.FirstOrDefault(p => scope.StartsWith(p.ScopePrefix, StringComparison.Ordinal));

    // ---- 設定
    [RequirePermission("storage:config:list")]
    [HttpGet("config")]
    public async Task<IActionResult> GetConfig() => Ok(AjaxResult.Success("操作成功", (await _svc.GetConfigAsync(HttpContext.RequestAborted)).Masked()));

    [RequirePermission("storage:config:edit")]
    [Log(Title = "檔案儲存設定", BusinessType = BusinessType.Update)]
    [HttpPut("config")]
    public async Task<IActionResult> SaveConfig([FromBody] StorageConfig body) { await _svc.SaveConfigAsync(body, Me.User.UserName, HttpContext.RequestAborted); return Ok(AjaxResult.Success()); }

    /// <summary>用畫面上填的設定（不用先儲存）實際寫入、讀回、刪除一個小檔。</summary>
    [RequirePermission("storage:config:edit")]
    [HttpPost("test")]
    public async Task<IActionResult> Test([FromBody] StorageConfig? body) { await _svc.TestAsync(body, HttpContext.RequestAborted); return Ok(AjaxResult.Success("測試成功：可以寫入、讀回與刪除")); }

    // ---- 上傳與下載
    /// <summary>上傳檔案（暫存）。<paramref name="scope"/> 決定權限，例如 <c>dyn:order</c>。回傳檔案編號，存資料時帶上。</summary>
    [HttpPost("upload")]
    [RequestSizeLimit(524_288_000)]
    [RequestFormLimits(MultipartBodyLengthLimit = 524_288_000)]
    public async Task<IActionResult> Upload([FromQuery] string scope, IFormFile file)
    {
        var policy = PolicyFor(scope ?? "") ?? throw new ServiceException("不支援的檔案範圍");
        if (!await policy.CanUploadAsync(scope!, Me, HttpContext.RequestAborted)) throw new ServiceException("沒有上傳權限");
        if (file is null) throw new ServiceException("請選擇檔案");
        await using var s = file.OpenReadStream();
        var f = await _svc.UploadAsync(s, file.Length, file.FileName, file.ContentType, scope!, Me, HttpContext.RequestAborted);
        return Ok(AjaxResult.Success("操作成功", new { fileId = f.FileId, fileName = f.FileName, size = f.Size }));
    }

    [HttpGet("file/{id:long}")]
    public async Task<IActionResult> Download(long id)
    {
        var f = await _svc.FindAsync(id, HttpContext.RequestAborted) ?? throw new ServiceException("檔案不存在");
        var ok = f.RefId is null ? f.UploaderId == Me.UserId : await (PolicyFor(f.Scope)?.CanReadAsync(f, Me, HttpContext.RequestAborted) ?? Task.FromResult(false));
        if (!ok) throw new ServiceException("沒有權限下載這個檔案");
        var stream = await _svc.OpenAsync(f, HttpContext.RequestAborted);
        Response.Headers["X-Content-Type-Options"] = "nosniff";
        return File(stream, string.IsNullOrWhiteSpace(f.ContentType) ? "application/octet-stream" : f.ContentType, f.FileName);
    }
}
