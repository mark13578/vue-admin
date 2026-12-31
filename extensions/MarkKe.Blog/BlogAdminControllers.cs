using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using MarkKe.Common.Abstractions;
using MarkKe.Common.Core.Domain;
using MarkKe.Common.Core.Page;
using MarkKe.Common.Exceptions;
using MarkKe.Framework.Aspect;
using MarkKe.Framework.Security;

namespace MarkKe.Blog;

public abstract class BlogAdminBase : ControllerBase
{
    protected LoginUser? Me => HttpContext.Items["LoginUser"] as LoginUser;
    protected string MyName => Me?.User.UserName ?? "unknown";
    protected static int Skip(PageQuery p) => (Math.Max(p.PageNum, 1) - 1) * Math.Clamp(p.PageSize, 1, 200);
    protected static int Take(PageQuery p) => Math.Clamp(p.PageSize, 1, 200);
    protected static IActionResult Rows<T>(IEnumerable<T> rows, long total) where T : notnull => new OkObjectResult(new TableDataInfo(rows.Cast<object>().ToList(), total));
    protected static long[] ParseIds(string ids) => ids.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(long.Parse).ToArray();
}

// ============================================================ 文章
[Authorize]
[ApiController]
[Route("blogadmin/article")]
public class BlogArticleAdminController : BlogAdminBase
{
    private readonly BlogDbContext _db;
    private readonly ITenantProvider _tenants;
    public BlogArticleAdminController(BlogDbContext db, ITenantProvider tenants) { _db = db; _tenants = tenants; }

    public class ArticleQuery { public string? Title { get; set; } public long? CategoryId { get; set; } public string? Status { get; set; } }

    public class ArticleSave
    {
        public long ArticleId { get; set; }
        public string Title { get; set; } = "";
        public string? Summary { get; set; }
        public string Content { get; set; } = "";
        public string? Cover { get; set; }
        public long? CategoryId { get; set; }
        public string Status { get; set; } = "0";
        public bool Pinned { get; set; }
        public bool AllowComment { get; set; } = true;
        public List<string>? TagNames { get; set; }
        /// <summary>md（Markdown）或 html（富文本編輯器）。</summary>
        public string ContentType { get; set; } = "md";
        public List<Attachment>? Attachments { get; set; }
    }

    public class Attachment { public string Name { get; set; } = ""; public string Url { get; set; } = ""; }

    /// <summary>前台網址與租戶代碼，讓管理頁能產生「查看文章」連結。</summary>
    [HttpGet("info")]
    public async Task<IActionResult> Info()
    {
        var t = await _tenants.FindByIdAsync(_db.CurrentTenantId);
        var code = t?.TenantCode ?? TenantConstants.DefaultTenantCode;
        return Ok(AjaxResult.Success(new { tenantCode = code, publicPath = "/blog/" + code }));
    }

    [RequirePermission("blog:article:list")]
    [HttpGet("list")]
    public async Task<IActionResult> List([FromQuery] ArticleQuery q, [FromQuery] PageQuery page)
    {
        var query = _db.Articles.AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(q.Title)) query = query.Where(a => a.Title.Contains(q.Title));
        if (q.CategoryId is not null) query = query.Where(a => a.CategoryId == q.CategoryId);
        if (!string.IsNullOrWhiteSpace(q.Status)) query = query.Where(a => a.Status == q.Status);
        var total = await query.LongCountAsync();
        var rows = await query.OrderByDescending(a => a.Pinned).ThenByDescending(a => a.ArticleId).Skip(Skip(page)).Take(Take(page))
            .Select(a => new { a.ArticleId, a.Title, a.CategoryId, a.Status, a.Pinned, a.AllowComment, a.Views, a.PublishTime, a.CreateTime }).ToListAsync();     // 列表不回傳全文
        return Rows(rows, total);
    }

    [RequirePermission("blog:article:query")]
    [HttpGet("{id:long}")]
    public async Task<IActionResult> Get(long id)
    {
        var a = await _db.Articles.AsNoTracking().FirstOrDefaultAsync(x => x.ArticleId == id) ?? throw new ServiceException("文章不存在");
        var tags = await (from at in _db.ArticleTags join t in _db.Tags on at.TagId equals t.TagId where at.ArticleId == id select t.TagName).ToListAsync();
        return Ok(AjaxResult.Success(new { a.ArticleId, a.Title, a.Summary, a.Content, a.ContentType, a.Cover, a.CategoryId, a.Status, a.Pinned, a.AllowComment, tagNames = tags, attachments = BlogJson.Attachments(a.Attachments) }));
    }

    /// <summary>即時預覽：用與前台相同的轉換（原始 HTML 已關閉）。</summary>
    [RequirePermission("blog:article:query")]
    [HttpPost("preview")]
    public IActionResult Preview([FromBody] PreviewRequest req) => Ok(AjaxResult.Success("操作成功", MarkdownRenderer.ToHtml(req.Content, req.ContentType == "html" ? "html" : "md")));
    public class PreviewRequest { public string? Content { get; set; } public string? ContentType { get; set; } }

    [RequirePermission("blog:article:add")]
    [Log(Title = "部落格文章", BusinessType = BusinessType.Insert)]
    [HttpPost]
    public async Task<IActionResult> Add([FromBody] ArticleSave s)
    {
        Validate(s);
        var a = new BlogArticle { CreateBy = MyName };
        Apply(a, s);
        _db.Articles.Add(a);
        await _db.SaveChangesAsync();
        await SetTagsAsync(a.ArticleId, s.TagNames);
        return Ok(AjaxResult.Success());
    }

    [RequirePermission("blog:article:edit")]
    [Log(Title = "部落格文章", BusinessType = BusinessType.Update)]
    [HttpPut]
    public async Task<IActionResult> Edit([FromBody] ArticleSave s)
    {
        Validate(s);
        var a = await _db.Articles.FirstOrDefaultAsync(x => x.ArticleId == s.ArticleId) ?? throw new ServiceException("文章不存在");
        a.UpdateBy = MyName;
        Apply(a, s);
        await _db.SaveChangesAsync();
        await SetTagsAsync(a.ArticleId, s.TagNames);
        return Ok(AjaxResult.Success());
    }

    [RequirePermission("blog:article:remove")]
    [Log(Title = "部落格文章", BusinessType = BusinessType.Delete)]
    [HttpDelete("{ids}")]
    public async Task<IActionResult> Remove(string ids)
    {
        var list = ParseIds(ids);
        await _db.Comments.Where(c => list.Contains(c.ArticleId)).ExecuteDeleteAsync();
        await _db.ArticleTags.Where(t => list.Contains(t.ArticleId)).ExecuteDeleteAsync();
        await _db.Articles.Where(a => list.Contains(a.ArticleId)).ExecuteDeleteAsync();
        return Ok(AjaxResult.Success());
    }

    private static void Validate(ArticleSave s)
    {
        s.Title = (s.Title ?? "").Trim();
        if (s.Title.Length == 0) throw new ServiceException("標題不能為空");
        if (s.Title.Length > 200) throw new ServiceException("標題最長 200 字");
        if (string.IsNullOrWhiteSpace(s.Content)) throw new ServiceException("內容不能為空");
        if (s.Summary is { Length: > 500 }) throw new ServiceException("摘要最長 500 字");
        if (!string.IsNullOrWhiteSpace(s.Cover) && !MarkdownRenderer.IsSafe(s.Cover)) throw new ServiceException("封面網址只能是 http、https 或站內路徑");
        if (s.Status is not ("0" or "1")) s.Status = "0";
        if (s.ContentType is not ("md" or "html")) s.ContentType = "md";
        if (s.Attachments is { Count: > 10 }) throw new ServiceException("附件最多 10 個");
        foreach (var f in s.Attachments ?? [])
        {
            f.Name = (f.Name ?? "").Trim(); f.Url = (f.Url ?? "").Trim();
            if (f.Name.Length is 0 or > 100) throw new ServiceException("附件名稱必填，最長 100 字");
            if (!MarkdownRenderer.IsSafe(f.Url)) throw new ServiceException("附件網址只能是 http、https 或站內路徑");
        }
    }

    private void Apply(BlogArticle a, ArticleSave s)
    {
        a.ContentType = s.ContentType; a.Attachments = s.Attachments is { Count: > 0 } ? BlogJson.Serialize(s.Attachments.Select(f => new { name = f.Name, url = f.Url })) : null;
        a.Title = s.Title; a.Summary = string.IsNullOrWhiteSpace(s.Summary) ? null : s.Summary.Trim(); a.Content = s.Content;
        a.Cover = string.IsNullOrWhiteSpace(s.Cover) ? null : s.Cover.Trim(); a.CategoryId = s.CategoryId;
        a.Pinned = s.Pinned; a.AllowComment = s.AllowComment;
        a.Status = s.Status;
        if (s.Status == "1" && a.PublishTime is null) a.PublishTime = DateTime.UtcNow;      // 第一次發布時記錄發布時間；轉回草稿再發布，時間不變
    }

    private async Task SetTagsAsync(long articleId, List<string>? names)
    {
        var wanted = (names ?? []).Select(n => n.Trim()).Where(n => n.Length > 0).Select(n => n.Length > 50 ? n[..50] : n).Distinct(StringComparer.OrdinalIgnoreCase).Take(20).ToList();
        var existing = await _db.Tags.ToListAsync();
        var ids = new List<long>();
        foreach (var name in wanted)
        {
            var tag = existing.FirstOrDefault(t => string.Equals(t.TagName, name, StringComparison.OrdinalIgnoreCase));
            if (tag is null) { tag = new BlogTag { TagName = name, CreateBy = MyName }; _db.Tags.Add(tag); await _db.SaveChangesAsync(); existing.Add(tag); }
            ids.Add(tag.TagId);
        }
        await _db.ArticleTags.Where(t => t.ArticleId == articleId).ExecuteDeleteAsync();
        foreach (var id in ids) _db.ArticleTags.Add(new BlogArticleTag { ArticleId = articleId, TagId = id });
        await _db.SaveChangesAsync();
    }
}

// ============================================================ 分類
[Authorize]
[ApiController]
[Route("blogadmin/category")]
public class BlogCategoryAdminController : BlogAdminBase
{
    private readonly BlogDbContext _db;
    public BlogCategoryAdminController(BlogDbContext db) => _db = db;

    [RequirePermission("blog:category:list")]
    [HttpGet("list")]
    public async Task<IActionResult> List([FromQuery] PageQuery page)
    {
        var total = await _db.Categories.LongCountAsync();
        var rows = await _db.Categories.AsNoTracking().OrderBy(c => c.OrderNum).ThenBy(c => c.CategoryId).Skip(Skip(page)).Take(Take(page)).ToListAsync();
        var counts = await _db.Articles.GroupBy(a => a.CategoryId).Select(g => new { g.Key, N = g.Count() }).ToListAsync();
        return Rows(rows.Select(c => new { c.CategoryId, c.CategoryName, c.OrderNum, c.Cover, articleCount = counts.FirstOrDefault(x => x.Key == c.CategoryId)?.N ?? 0 }), total);
    }

    /// <summary>下拉選單用（文章表單與搜尋）。登入即可，不需要分類管理權限。</summary>
    [HttpGet("optionselect")]
    public async Task<IActionResult> Options()
        => Ok(AjaxResult.Success(await _db.Categories.AsNoTracking().OrderBy(c => c.OrderNum).ThenBy(c => c.CategoryId).Select(c => new { c.CategoryId, c.CategoryName }).ToListAsync()));

    public class CategorySave { public long CategoryId { get; set; } public string CategoryName { get; set; } = ""; public int OrderNum { get; set; } public string? Cover { get; set; } }

    [RequirePermission("blog:category:add")]
    [Log(Title = "部落格分類", BusinessType = BusinessType.Insert)]
    [HttpPost]
    public async Task<IActionResult> Add([FromBody] CategorySave s)
    {
        var name = Check(s);
        if (await _db.Categories.AnyAsync(c => c.CategoryName == name)) throw new ServiceException($"分類「{name}」已存在");
        _db.Categories.Add(new BlogCategory { CategoryName = name, OrderNum = s.OrderNum, Cover = CheckCover(s.Cover), CreateBy = MyName });
        await _db.SaveChangesAsync();
        return Ok(AjaxResult.Success());
    }

    [RequirePermission("blog:category:edit")]
    [Log(Title = "部落格分類", BusinessType = BusinessType.Update)]
    [HttpPut]
    public async Task<IActionResult> Edit([FromBody] CategorySave s)
    {
        var name = Check(s);
        var c = await _db.Categories.FirstOrDefaultAsync(x => x.CategoryId == s.CategoryId) ?? throw new ServiceException("分類不存在");
        if (await _db.Categories.AnyAsync(x => x.CategoryName == name && x.CategoryId != s.CategoryId)) throw new ServiceException($"分類「{name}」已存在");
        c.CategoryName = name; c.OrderNum = s.OrderNum; c.Cover = CheckCover(s.Cover); c.UpdateBy = MyName;
        await _db.SaveChangesAsync();
        return Ok(AjaxResult.Success());
    }

    [RequirePermission("blog:category:remove")]
    [Log(Title = "部落格分類", BusinessType = BusinessType.Delete)]
    [HttpDelete("{ids}")]
    public async Task<IActionResult> Remove(string ids)
    {
        var list = ParseIds(ids);
        var used = await _db.Articles.CountAsync(a => a.CategoryId != null && list.Contains(a.CategoryId.Value));
        if (used > 0) throw new ServiceException($"還有 {used} 篇文章使用這個分類，請先改文章的分類");
        await _db.Categories.Where(c => list.Contains(c.CategoryId)).ExecuteDeleteAsync();
        return Ok(AjaxResult.Success());
    }

    private static string? CheckCover(string? cover)
    {
        if (string.IsNullOrWhiteSpace(cover)) return null;
        if (!MarkdownRenderer.IsSafe(cover)) throw new ServiceException("圖片網址只能是 http、https 或站內路徑");
        return cover.Trim();
    }

    private static string Check(CategorySave s)
    {
        var name = (s.CategoryName ?? "").Trim();
        if (name.Length == 0 || name.Length > 50) throw new ServiceException("分類名稱必填，最長 50 字");
        return name;
    }
}

// ============================================================ 標籤
[Authorize]
[ApiController]
[Route("blogadmin/tag")]
public class BlogTagAdminController : BlogAdminBase
{
    private readonly BlogDbContext _db;
    public BlogTagAdminController(BlogDbContext db) => _db = db;

    [RequirePermission("blog:tag:list")]
    [HttpGet("list")]
    public async Task<IActionResult> List([FromQuery] PageQuery page, [FromQuery] string? tagName)
    {
        var query = _db.Tags.AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(tagName)) query = query.Where(t => t.TagName.Contains(tagName));
        var total = await query.LongCountAsync();
        var rows = await query.OrderBy(t => t.TagName).Skip(Skip(page)).Take(Take(page)).ToListAsync();
        var ids = rows.Select(t => t.TagId).ToList();
        var counts = await _db.ArticleTags.Where(x => ids.Contains(x.TagId)).GroupBy(x => x.TagId).Select(g => new { g.Key, N = g.Count() }).ToListAsync();
        return Rows(rows.Select(t => new { t.TagId, t.TagName, articleCount = counts.FirstOrDefault(x => x.Key == t.TagId)?.N ?? 0 }), total);
    }

    [HttpGet("optionselect")]
    public async Task<IActionResult> Options() => Ok(AjaxResult.Success(await _db.Tags.AsNoTracking().OrderBy(t => t.TagName).Select(t => t.TagName).ToListAsync()));

    public class TagSave { public string TagName { get; set; } = ""; }

    [RequirePermission("blog:tag:add")]
    [Log(Title = "部落格標籤", BusinessType = BusinessType.Insert)]
    [HttpPost]
    public async Task<IActionResult> Add([FromBody] TagSave s)
    {
        var name = (s.TagName ?? "").Trim();
        if (name.Length == 0 || name.Length > 50) throw new ServiceException("標籤名稱必填，最長 50 字");
        if ((await _db.Tags.Select(t => t.TagName).ToListAsync()).Any(n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase))) throw new ServiceException($"標籤「{name}」已存在");
        _db.Tags.Add(new BlogTag { TagName = name, CreateBy = MyName });
        await _db.SaveChangesAsync();
        return Ok(AjaxResult.Success());
    }

    [RequirePermission("blog:tag:remove")]
    [Log(Title = "部落格標籤", BusinessType = BusinessType.Delete)]
    [HttpDelete("{ids}")]
    public async Task<IActionResult> Remove(string ids)
    {
        var list = ParseIds(ids);
        await _db.ArticleTags.Where(x => list.Contains(x.TagId)).ExecuteDeleteAsync();      // 文章本身保留，只是不再掛這個標籤
        await _db.Tags.Where(t => list.Contains(t.TagId)).ExecuteDeleteAsync();
        return Ok(AjaxResult.Success());
    }
}

// ============================================================ 留言審核
[Authorize]
[ApiController]
[Route("blogadmin/comment")]
public class BlogCommentAdminController : BlogAdminBase
{
    private readonly BlogDbContext _db;
    public BlogCommentAdminController(BlogDbContext db) => _db = db;

    /// <summary>Scope：article 只看文章留言、board 只看留言板、空白全部。</summary>
    public class CommentQuery { public string? Status { get; set; } public string? Keyword { get; set; } public long? ArticleId { get; set; } public string? Scope { get; set; } }

    [RequirePermission("blog:comment:list")]
    [HttpGet("list")]
    public async Task<IActionResult> List([FromQuery] CommentQuery q, [FromQuery] PageQuery page)
    {
        var query = from c in _db.Comments.AsNoTracking()
                    join a in _db.Articles on c.ArticleId equals a.ArticleId into aj
                    from a in aj.DefaultIfEmpty()
                    select new { c.CommentId, c.ArticleId, ArticleTitle = c.ArticleId == 0 ? "（留言板）" : a == null ? "" : a.Title, c.Nickname, c.Email, c.Content, c.Ip, c.UserAgent, c.Status, c.ParentId, c.LikeNum, c.IsAuthor, c.CreateTime };
        if (!string.IsNullOrWhiteSpace(q.Status)) query = query.Where(x => x.Status == q.Status);
        if (q.ArticleId is not null) query = query.Where(x => x.ArticleId == q.ArticleId);
        if (q.Scope == "board") query = query.Where(x => x.ArticleId == 0);
        else if (q.Scope == "article") query = query.Where(x => x.ArticleId != 0);
        if (!string.IsNullOrWhiteSpace(q.Keyword)) query = query.Where(x => x.Content.Contains(q.Keyword) || x.Nickname.Contains(q.Keyword));
        var total = await query.LongCountAsync();
        return Rows(await query.OrderByDescending(x => x.CommentId).Skip(Skip(page)).Take(Take(page)).ToListAsync(), total);
    }

    [RequirePermission("blog:comment:edit")]
    [Log(Title = "部落格留言", BusinessType = BusinessType.Update)]
    [HttpPut("approve/{ids}")]
    public async Task<IActionResult> Approve(string ids)
    {
        var list = ParseIds(ids);
        await _db.Comments.Where(c => list.Contains(c.CommentId)).ExecuteUpdateAsync(s => s.SetProperty(c => c.Status, "1"));
        return Ok(AjaxResult.Success());
    }

    [RequirePermission("blog:comment:remove")]
    [Log(Title = "部落格留言", BusinessType = BusinessType.Delete)]
    [HttpDelete("{ids}")]
    public async Task<IActionResult> Remove(string ids)
    {
        var list = ParseIds(ids);
        await _db.Comments.Where(c => list.Contains(c.CommentId) || (c.MainId != null && list.Contains(c.MainId.Value))).ExecuteDeleteAsync();      // 刪掉頂層留言時，底下的回覆一併刪除
        return Ok(AjaxResult.Success());
    }

    public class ReplyRequest { public long ParentId { get; set; } public string Content { get; set; } = ""; }

    /// <summary>站長回覆：直接顯示（不用審核），並標示為站長。</summary>
    [RequirePermission("blog:comment:edit")]
    [Log(Title = "部落格留言", BusinessType = BusinessType.Insert)]
    [HttpPost("reply")]
    public async Task<IActionResult> Reply([FromBody] ReplyRequest req)
    {
        var content = (req.Content ?? "").Trim();
        if (content.Length is 0 or > 1000) throw new ServiceException("回覆內容必填，最長 1000 字");
        var parent = await _db.Comments.FirstOrDefaultAsync(c => c.CommentId == req.ParentId) ?? throw new ServiceException("要回覆的留言不存在");
        if (parent.Status != "1") parent.Status = "1";                       // 回覆即視為通過審核
        _db.Comments.Add(new BlogComment
        {
            ArticleId = parent.ArticleId, ParentId = parent.CommentId, MainId = parent.MainId ?? parent.CommentId,
            Nickname = Me?.User.NickName is { Length: > 0 } n ? n : MyName, Content = content, Status = "1", IsAuthor = true
        });
        await _db.SaveChangesAsync();
        return Ok(AjaxResult.Success());
    }
}
