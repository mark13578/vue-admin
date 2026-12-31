using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using MarkKe.Common.Core.Domain;
using MarkKe.Common.Core.Page;
using MarkKe.Common.Exceptions;
using MarkKe.Framework.Aspect;
using MarkKe.Framework.Security;

namespace MarkKe.Blog;

// ============================================================ 隨筆
[Authorize]
[ApiController]
[Route("blogadmin/essay")]
public class BlogEssayAdminController : BlogAdminBase
{
    private readonly BlogDbContext _db;
    public BlogEssayAdminController(BlogDbContext db) => _db = db;

    public class EssaySave { public long EssayId { get; set; } public string Content { get; set; } = ""; public string Status { get; set; } = "1"; public bool Pinned { get; set; } }

    [RequirePermission("blog:essay:list")]
    [HttpGet("list")]
    public async Task<IActionResult> List([FromQuery] PageQuery page, [FromQuery] string? keyword, [FromQuery] string? status)
    {
        var query = _db.Essays.AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(keyword)) query = query.Where(e => e.Content.Contains(keyword));
        if (!string.IsNullOrWhiteSpace(status)) query = query.Where(e => e.Status == status);
        var total = await query.LongCountAsync();
        return Rows(await query.OrderByDescending(e => e.Pinned).ThenByDescending(e => e.EssayId).Skip(Skip(page)).Take(Take(page)).ToListAsync(), total);
    }

    [RequirePermission("blog:essay:list")]
    [HttpGet("{id:long}")]
    public async Task<IActionResult> Get(long id) => Ok(AjaxResult.Success(await _db.Essays.AsNoTracking().FirstOrDefaultAsync(e => e.EssayId == id) ?? throw new ServiceException("隨筆不存在")));

    [RequirePermission("blog:essay:add")]
    [Log(Title = "部落格隨筆", BusinessType = BusinessType.Insert)]
    [HttpPost]
    public async Task<IActionResult> Add([FromBody] EssaySave s)
    {
        Check(s);
        _db.Essays.Add(new BlogEssay { Content = s.Content, Status = s.Status, Pinned = s.Pinned, PublishTime = s.Status == "1" ? DateTime.UtcNow : null, CreateBy = MyName });
        await _db.SaveChangesAsync();
        return Ok(AjaxResult.Success());
    }

    [RequirePermission("blog:essay:edit")]
    [Log(Title = "部落格隨筆", BusinessType = BusinessType.Update)]
    [HttpPut]
    public async Task<IActionResult> Edit([FromBody] EssaySave s)
    {
        Check(s);
        var e = await _db.Essays.FirstOrDefaultAsync(x => x.EssayId == s.EssayId) ?? throw new ServiceException("隨筆不存在");
        e.Content = s.Content; e.Pinned = s.Pinned; e.Status = s.Status; e.UpdateBy = MyName;
        if (s.Status == "1" && e.PublishTime is null) e.PublishTime = DateTime.UtcNow;
        await _db.SaveChangesAsync();
        return Ok(AjaxResult.Success());
    }

    [RequirePermission("blog:essay:remove")]
    [Log(Title = "部落格隨筆", BusinessType = BusinessType.Delete)]
    [HttpDelete("{ids}")]
    public async Task<IActionResult> Remove(string ids)
    {
        var list = ParseIds(ids);
        await _db.Essays.Where(e => list.Contains(e.EssayId)).ExecuteDeleteAsync();
        return Ok(AjaxResult.Success());
    }

    private static void Check(EssaySave s)
    {
        s.Content = (s.Content ?? "").Trim();
        if (s.Content.Length is 0 or > 4000) throw new ServiceException("內容必填，最長 4000 字");
        if (s.Status is not ("0" or "1")) s.Status = "1";
    }
}

// ============================================================ 友情連結
[Authorize]
[ApiController]
[Route("blogadmin/link")]
public class BlogLinkAdminController : BlogAdminBase
{
    private readonly BlogDbContext _db;
    public BlogLinkAdminController(BlogDbContext db) => _db = db;

    public class LinkSave
    {
        public long LinkId { get; set; }
        public string LinkName { get; set; } = "";
        public string Url { get; set; } = "";
        public string? Logo { get; set; }
        public string? Description { get; set; }
        public int OrderNum { get; set; }
        public string Status { get; set; } = "0";
    }

    [RequirePermission("blog:link:list")]
    [HttpGet("list")]
    public async Task<IActionResult> List([FromQuery] PageQuery page, [FromQuery] string? linkName)
    {
        var query = _db.Links.AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(linkName)) query = query.Where(l => l.LinkName.Contains(linkName));
        var total = await query.LongCountAsync();
        return Rows(await query.OrderBy(l => l.OrderNum).ThenBy(l => l.LinkId).Skip(Skip(page)).Take(Take(page)).ToListAsync(), total);
    }

    [RequirePermission("blog:link:list")]
    [HttpGet("{id:long}")]
    public async Task<IActionResult> Get(long id) => Ok(AjaxResult.Success(await _db.Links.AsNoTracking().FirstOrDefaultAsync(l => l.LinkId == id) ?? throw new ServiceException("連結不存在")));

    [RequirePermission("blog:link:add")]
    [Log(Title = "友情連結", BusinessType = BusinessType.Insert)]
    [HttpPost]
    public async Task<IActionResult> Add([FromBody] LinkSave s)
    {
        Check(s);
        _db.Links.Add(new BlogLink { LinkName = s.LinkName, Url = s.Url, Logo = s.Logo, Description = s.Description, OrderNum = s.OrderNum, Status = s.Status, CreateBy = MyName });
        await _db.SaveChangesAsync();
        return Ok(AjaxResult.Success());
    }

    [RequirePermission("blog:link:edit")]
    [Log(Title = "友情連結", BusinessType = BusinessType.Update)]
    [HttpPut]
    public async Task<IActionResult> Edit([FromBody] LinkSave s)
    {
        Check(s);
        var l = await _db.Links.FirstOrDefaultAsync(x => x.LinkId == s.LinkId) ?? throw new ServiceException("連結不存在");
        l.LinkName = s.LinkName; l.Url = s.Url; l.Logo = s.Logo; l.Description = s.Description; l.OrderNum = s.OrderNum; l.Status = s.Status; l.UpdateBy = MyName;
        await _db.SaveChangesAsync();
        return Ok(AjaxResult.Success());
    }

    [RequirePermission("blog:link:remove")]
    [Log(Title = "友情連結", BusinessType = BusinessType.Delete)]
    [HttpDelete("{ids}")]
    public async Task<IActionResult> Remove(string ids)
    {
        var list = ParseIds(ids);
        await _db.Links.Where(l => list.Contains(l.LinkId)).ExecuteDeleteAsync();
        return Ok(AjaxResult.Success());
    }

    private static void Check(LinkSave s)
    {
        s.LinkName = (s.LinkName ?? "").Trim(); s.Url = (s.Url ?? "").Trim();
        if (s.LinkName.Length is 0 or > 50) throw new ServiceException("網站名稱必填，最長 50 字");
        // 友情連結必須是完整的 http(s) 網址，不接受站內路徑或其他協定
        if (!(Uri.TryCreate(s.Url, UriKind.Absolute, out var u) && u.Scheme is "http" or "https") || s.Url.Length > 500) throw new ServiceException("網址必須是 http:// 或 https:// 開頭的完整網址");
        if (!string.IsNullOrWhiteSpace(s.Logo) && !MarkdownRenderer.IsSafe(s.Logo)) throw new ServiceException("Logo 網址只能是 http、https 或站內路徑");
        if (s.Description is { Length: > 200 }) throw new ServiceException("說明最長 200 字");
        if (s.Status is not ("0" or "1")) s.Status = "0";
    }
}

// ============================================================ 檔案管理（上傳、列表、刪除）
[Authorize]
[ApiController]
[Route("blogadmin/file")]
public class BlogFileAdminController : BlogAdminBase
{
    /// <summary>可上傳的副檔名。刻意不含 svg、html 等可能夾帶腳本的格式。</summary>
    private static readonly string[] Allowed = [".png", ".jpg", ".jpeg", ".gif", ".webp", ".pdf", ".zip", ".7z", ".rar", ".txt", ".md", ".doc", ".docx", ".xls", ".xlsx", ".ppt", ".pptx", ".csv", ".mp3", ".mp4"];
    private static readonly string[] Images = [".png", ".jpg", ".jpeg", ".gif", ".webp"];

    private readonly BlogDbContext _db;
    private readonly IConfiguration _config;
    private readonly IWebHostEnvironment _env;
    private readonly BlogStorageService _storage;
    public BlogFileAdminController(BlogDbContext db, IConfiguration config, IWebHostEnvironment env, BlogStorageService storage) { _db = db; _config = config; _env = env; _storage = storage; }

    public static string UploadRoot(IConfiguration config, IWebHostEnvironment env)
        => config["Upload:Root"] is { Length: > 0 } up ? Path.GetFullPath(up) : Path.Combine(env.ContentRootPath, "uploads");

    [RequirePermission("blog:file:list")]
    [HttpGet("list")]
    public async Task<IActionResult> List([FromQuery] PageQuery page, [FromQuery] string? fileName, [FromQuery] string? type)
    {
        var query = _db.Files.AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(fileName)) query = query.Where(f => f.FileName.Contains(fileName));
        if (type == "image") query = query.Where(f => Images.Contains(f.Ext));
        else if (type == "other") query = query.Where(f => !Images.Contains(f.Ext));
        var total = await query.LongCountAsync();
        return Rows(await query.OrderByDescending(f => f.FileId).Skip(Skip(page)).Take(Take(page)).ToListAsync(), total);
    }

    [RequirePermission("blog:file:add")]
    [Log(Title = "部落格檔案", BusinessType = BusinessType.Insert)]
    [HttpPost("upload")]
    [RequestSizeLimit(64 * 1024 * 1024)]
    public async Task<IActionResult> Upload(IFormFile? file)
    {
        if (file is null || file.Length == 0) throw new ServiceException("請選擇要上傳的檔案");
        var maxMb = Math.Clamp(_config.GetValue("Blog:MaxUploadMb", 10), 1, 60);
        if (file.Length > maxMb * 1024L * 1024L) throw new ServiceException($"檔案不可超過 {maxMb} MB");
        var ext = Path.GetExtension(file.FileName).ToLowerInvariant();
        if (!Allowed.Contains(ext)) throw new ServiceException("不支援的檔案類型（可上傳圖片、PDF、壓縮檔、Office 文件、文字、音訊與 mp4）");

        var tenantId = _db.CurrentTenantId;
        var key = $"blog/{tenantId}/{DateTime.UtcNow:yyyyMM}/{Guid.NewGuid():N}{ext}";           // 檔名一律重新產生，不使用使用者提供的路徑
        await using var stream = file.OpenReadStream();
        var (storage, objectKey, url) = await _storage.SaveAsync(stream, file.Length, key, file.ContentType, HttpContext.RequestAborted);

        var original = Path.GetFileName(file.FileName);
        if (original.Length > 200) original = original[^200..];
        var row = new BlogFile { FileName = original, Ext = ext, Size = file.Length, Url = url, Storage = storage, ObjectKey = objectKey, CreateBy = MyName };
        _db.Files.Add(row);
        await _db.SaveChangesAsync();
        return Ok(AjaxResult.Success("操作成功", new { row.FileId, row.FileName, row.Url, row.Ext, row.Size }));
    }

    [RequirePermission("blog:file:remove")]
    [Log(Title = "部落格檔案", BusinessType = BusinessType.Delete)]
    [HttpDelete("{ids}")]
    public async Task<IActionResult> Remove(string ids)
    {
        var list = ParseIds(ids);
        var rows = await _db.Files.Where(f => list.Contains(f.FileId)).ToListAsync();
        var leftover = 0;
        foreach (var f in rows) if (!await _storage.DeleteAsync(f.Storage, f.ObjectKey ?? LegacyKey(f.Url))) leftover++;
        _db.Files.RemoveRange(rows);
        await _db.SaveChangesAsync();
        return Ok(leftover == 0 ? AjaxResult.Success() : AjaxResult.Success($"紀錄已刪除，但有 {leftover} 個檔案無法從儲存空間刪除（儲存設定已變更或連線失敗），請自行清理"));
    }

    private static string? LegacyKey(string url) => url.StartsWith("/profile/") ? url["/profile/".Length..] : null;

}

// ============================================================ 留言黑名單
[Authorize]
[ApiController]
[Route("blogadmin/block")]
public class BlogBlockAdminController : BlogAdminBase
{
    private readonly BlogDbContext _db;
    public BlogBlockAdminController(BlogDbContext db) => _db = db;

    public class BlockSave { public string Kind { get; set; } = "ip"; public string Value { get; set; } = ""; public string? Reason { get; set; } }

    [RequirePermission("blog:comment:list")]
    [HttpGet("list")]
    public async Task<IActionResult> List([FromQuery] PageQuery page)
    {
        var query = _db.Blocks.AsNoTracking();
        var total = await query.LongCountAsync();
        return Rows(await query.OrderByDescending(b => b.BlockId).Skip(Skip(page)).Take(Take(page)).ToListAsync(), total);
    }

    [RequirePermission("blog:comment:edit")]
    [Log(Title = "部落格黑名單", BusinessType = BusinessType.Insert)]
    [HttpPost]
    public async Task<IActionResult> Add([FromBody] BlockSave s)
    {
        s.Value = (s.Value ?? "").Trim();
        if (s.Kind is not ("ip" or "nickname")) throw new ServiceException("類型只能是 ip 或 nickname");
        if (s.Value.Length is 0 or > 100) throw new ServiceException("內容必填，最長 100 字");
        if (s.Reason is { Length: > 200 }) throw new ServiceException("原因最長 200 字");
        if (await _db.Blocks.AnyAsync(b => b.Kind == s.Kind && b.Value == s.Value)) throw new ServiceException("已經在黑名單裡了");
        _db.Blocks.Add(new BlogBlock { Kind = s.Kind, Value = s.Value, Reason = s.Reason, CreateBy = MyName });
        await _db.SaveChangesAsync();
        return Ok(AjaxResult.Success());
    }

    [RequirePermission("blog:comment:edit")]
    [Log(Title = "部落格黑名單", BusinessType = BusinessType.Delete)]
    [HttpDelete("{ids}")]
    public async Task<IActionResult> Remove(string ids)
    {
        var list = ParseIds(ids);
        await _db.Blocks.Where(b => list.Contains(b.BlockId)).ExecuteDeleteAsync();
        return Ok(AjaxResult.Success());
    }
}

// ============================================================ 檔案儲存設定（每租戶）
[Authorize]
[ApiController]
[Route("blogadmin/storage")]
public class BlogStorageAdminController : BlogAdminBase
{
    private readonly BlogStorageService _storage;
    public BlogStorageAdminController(BlogStorageService storage) => _storage = storage;

    [RequirePermission("blog:file:config")]
    [HttpGet]
    public async Task<IActionResult> Get() => Ok(AjaxResult.Success("操作成功", (await _storage.GetConfigAsync()).Masked()));

    [RequirePermission("blog:file:config")]
    [Log(Title = "部落格檔案儲存設定", BusinessType = BusinessType.Update)]
    [HttpPut]
    public async Task<IActionResult> Save([FromBody] StorageConfig config)
    {
        await _storage.SaveConfigAsync(config, MyName);
        return Ok(AjaxResult.Success());
    }

    /// <summary>用表單上目前填的設定（機密欄位維持遮蔽 = 用已儲存的值）上傳一個小檔再刪除，確認可用。</summary>
    [RequirePermission("blog:file:config")]
    [HttpPost("test")]
    public async Task<IActionResult> Test([FromBody] StorageConfig config)
    {
        await _storage.TestAsync(config, HttpContext.RequestAborted);
        return Ok(AjaxResult.Success("連線成功，可以上傳與刪除檔案"));
    }
}
