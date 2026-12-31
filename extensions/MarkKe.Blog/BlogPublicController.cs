using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Xml.Linq;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using MarkKe.Common.Abstractions;

namespace MarkKe.Blog;

/// <summary>依網址的租戶代碼決定這個請求屬於哪個租戶；租戶不存在、已停用或到期就回 404。</summary>
public sealed class BlogTenantFilter : IAsyncActionFilter
{
    public const string ItemKey = "BlogTenant";
    private readonly ITenantProvider _tenants;
    private readonly ITenantContext _context;
    public BlogTenantFilter(ITenantProvider tenants, ITenantContext context) { _tenants = tenants; _context = context; }

    public async Task OnActionExecutionAsync(ActionExecutingContext ctx, ActionExecutionDelegate next)
    {
        if (ctx.ActionDescriptor.EndpointMetadata.OfType<SkipTenantFilterAttribute>().Any()) { await next(); return; }
        var code = ctx.RouteData.Values["tenant"]?.ToString()?.Trim().ToLowerInvariant() ?? "";
        var t = code.Length == 0 ? null : await _tenants.FindByCodeAsync(code);
        if (t is null || !t.IsUsable(DateTime.UtcNow) || _context is not TenantContext tc) { ctx.Result = new NotFoundResult(); return; }
        tc.Use(t.TenantId);
        ctx.HttpContext.Items[ItemKey] = t;
        await next();
    }
}

/// <summary>
/// 前台公開頁面：免登入，伺服器端直接產生 HTML（搜尋引擎抓得到，也不需要重新建置前端）。
/// 網址：<c>/blog/{租戶代碼}</c>（列表，可帶 q、category、tag、page）、<c>/blog/{租戶代碼}/post/{編號}</c>、<c>/blog/{租戶代碼}/feed.xml</c>。
/// </summary>
[AllowAnonymous]
[ApiController]
[TypeFilter(typeof(BlogTenantFilter))]
[Route("blog")]
public class BlogPublicController : ControllerBase
{
    private const int PageSize = 10;
    private readonly BlogDbContext _db;
    private readonly ICacheService _cache;
    private readonly bool _requireApproval;

    public BlogPublicController(BlogDbContext db, ICacheService cache, IConfiguration configuration)
    {
        _db = db; _cache = cache;
        _requireApproval = configuration.GetValue("Blog:CommentsRequireApproval", true);
    }

    private TenantInfo Tenant => (TenantInfo)HttpContext.Items[BlogTenantFilter.ItemKey]!;
    private string Base => "/blog/" + Tenant.TenantCode;
    private IActionResult Html(string html) => new ContentResult { Content = html, ContentType = "text/html; charset=utf-8", StatusCode = 200 };

    // 時間先在程式裡取好再當參數傳入：直接寫 DateTime.UtcNow，MySQL 會翻成 UTC_TIMESTAMP()（只到秒），剛發布的文章會有一秒內看不到
    private IQueryable<BlogArticle> Published() { var now = DateTime.UtcNow; return _db.Articles.AsNoTracking().Where(a => a.Status == "1" && a.PublishTime <= now); }

    /// <summary>/blog 沒有租戶代碼時導向預設租戶（此路由不經過租戶篩選，所以另外寫）。</summary>
    [HttpGet("")]
    [SkipTenantFilter]
    public IActionResult Root() => Redirect("/blog/" + TenantConstants.DefaultTenantCode);

    /// <summary>內嵌的前台資源（程式碼上色用的 highlight.js，BSD-3 授權，隨模組一起發行，不連外部 CDN）。</summary>
    [HttpGet("assets/{file}")]
    [SkipTenantFilter]
    public IActionResult Asset(string file)
    {
        var type = file switch { "highlight.min.js" => "text/javascript", "hljs-light.css" => "text/css", _ => null };
        var stream = type is null ? null : typeof(BlogPublicController).Assembly.GetManifestResourceStream("assets/" + file);
        if (stream is null) return NotFound();
        Response.Headers.CacheControl = "public, max-age=86400";
        return File(stream, type + "; charset=utf-8");
    }

    [HttpGet("{tenant}")]
    public async Task<IActionResult> Index(string tenant, string? q, long? category, long? tag, int page = 1)
    {
        var query = Published();
        string? heading = null, catCover = null;
        if (!string.IsNullOrWhiteSpace(q))
        {
            q = q.Trim().Length > 50 ? q.Trim()[..50] : q.Trim();
            query = query.Where(a => a.Title.Contains(q) || (a.Summary != null && a.Summary.Contains(q)) || a.Content.Contains(q));
            heading = "搜尋：" + q;
        }
        if (category is not null)
        {
            query = query.Where(a => a.CategoryId == category);
            var cat = await _db.Categories.AsNoTracking().FirstOrDefaultAsync(c => c.CategoryId == category);
            heading = "分類：" + (cat?.CategoryName ?? "（不存在）");
            if (cat?.Cover is { Length: > 0 } cv && MarkdownRenderer.IsSafe(cv)) catCover = cv;
        }
        if (tag is not null)
        {
            var ids = _db.ArticleTags.Where(t => t.TagId == tag).Select(t => t.ArticleId);
            query = query.Where(a => ids.Contains(a.ArticleId));
            heading = "標籤：" + (await _db.Tags.Where(t => t.TagId == tag).Select(t => t.TagName).FirstOrDefaultAsync() ?? "（不存在）");
        }

        page = Math.Max(page, 1);
        var total = await query.CountAsync();
        var rows = await query.OrderByDescending(a => a.Pinned).ThenByDescending(a => a.PublishTime).Skip((page - 1) * PageSize).Take(PageSize)
            .Select(a => new { a.ArticleId, a.Title, a.Summary, a.Cover, a.Pinned, a.Views, a.PublishTime, a.CategoryId, a.ContentType, Excerpt = a.Summary == null ? a.Content.Substring(0, Math.Min(a.Content.Length, 1200)) : "" }).ToListAsync();
        var catNames = await _db.Categories.AsNoTracking().ToDictionaryAsync(c => c.CategoryId, c => c.CategoryName);

        var sb = new StringBuilder();
        if (heading is not null) sb.Append($"<h2 class=\"heading\">{E(heading)}</h2>");
        if (catCover is not null) sb.Append($"<img class=\"cover\" src=\"{E(catCover)}\" alt=\"\">");
        if (rows.Count == 0) sb.Append("<p class=\"empty\">還沒有文章。</p>");
        foreach (var a in rows)
        {
            var summary = a.Summary ?? MarkdownRenderer.ToPlainText(a.Excerpt, 160, a.ContentType);
            sb.Append("<article class=\"card\">");
            if (!string.IsNullOrEmpty(a.Cover) && MarkdownRenderer.IsSafe(a.Cover)) sb.Append($"<a href=\"{Base}/post/{a.ArticleId}\"><img class=\"cover\" src=\"{E(a.Cover)}\" alt=\"\" loading=\"lazy\"></a>");
            sb.Append($"<h2><a href=\"{Base}/post/{a.ArticleId}\">{(a.Pinned ? "<span class=\"pin\">置頂</span>" : "")}{E(a.Title)}</a></h2>");
            sb.Append($"<div class=\"meta\">{Date(a.PublishTime)}");
            if (a.CategoryId is not null && catNames.TryGetValue(a.CategoryId.Value, out var cn)) sb.Append($" · <a href=\"{Base}?category={a.CategoryId}\">{E(cn)}</a>");
            sb.Append($" · {a.Views} 次瀏覽</div><p>{E(summary)}</p></article>");
        }
        var pages = (int)Math.Ceiling(total / (double)PageSize);
        if (pages > 1)
        {
            var qs = new StringBuilder();
            if (!string.IsNullOrWhiteSpace(q)) qs.Append("&q=").Append(Uri.EscapeDataString(q));
            if (category is not null) qs.Append("&category=").Append(category);
            if (tag is not null) qs.Append("&tag=").Append(tag);
            sb.Append("<nav class=\"pager\">");
            if (page > 1) sb.Append($"<a href=\"{Base}?page={page - 1}{qs}\">« 上一頁</a>");
            sb.Append($"<span>第 {page} / {pages} 頁</span>");
            if (page < pages) sb.Append($"<a href=\"{Base}?page={page + 1}{qs}\">下一頁 »</a>");
            sb.Append("</nav>");
        }
        return Html(await LayoutAsync(heading ?? "", sb.ToString(), q));
    }

    [HttpGet("{tenant}/post/{id:long}")]
    public async Task<IActionResult> Post(string tenant, long id, string? msg, long? reply)
    {
        var a = await Published().FirstOrDefaultAsync(x => x.ArticleId == id);
        if (a is null) return NotFound();
        await _db.Articles.Where(x => x.ArticleId == id).ExecuteUpdateAsync(s => s.SetProperty(x => x.Views, x => x.Views + 1));
        a.Views++;

        var tags = await (from at in _db.ArticleTags.AsNoTracking() join t in _db.Tags on at.TagId equals t.TagId where at.ArticleId == id orderby t.TagName select new { t.TagId, t.TagName }).ToListAsync();
        var cat = a.CategoryId is null ? null : await _db.Categories.AsNoTracking().FirstOrDefaultAsync(c => c.CategoryId == a.CategoryId);

        var sb = new StringBuilder("<article class=\"post\">");
        sb.Append($"<h1>{E(a.Title)}</h1><div class=\"meta\">{Date(a.PublishTime)}");
        if (cat is not null) sb.Append($" · <a href=\"{Base}?category={cat.CategoryId}\">{E(cat.CategoryName)}</a>");
        sb.Append($" · {a.Views} 次瀏覽</div>");
        if (!string.IsNullOrEmpty(a.Cover) && MarkdownRenderer.IsSafe(a.Cover)) sb.Append($"<img class=\"cover\" src=\"{E(a.Cover)}\" alt=\"\">");
        sb.Append("<div class=\"content\">").Append(MarkdownRenderer.ToHtml(a.Content, a.ContentType)).Append("</div>");
        var files = BlogJson.Attachments(a.Attachments);
        if (files.Count > 0)
            sb.Append("<div class=\"files\"><h4>附件</h4><ul>").Append(string.Concat(files.Select(f => $"<li><a href=\"{E(f.Url)}\" download rel=\"nofollow\">{E(f.Name)}</a></li>"))).Append("</ul></div>");
        if (tags.Count > 0) sb.Append("<div class=\"tags\">").Append(string.Concat(tags.Select(t => $"<a href=\"{Base}?tag={t.TagId}\">#{E(t.TagName)}</a>"))).Append("</div>");
        sb.Append("</article>");
        sb.Append(await CommentSectionAsync(id, $"{Base}/post/{id}", $"{Base}/post/{id}/comment", a.AllowComment, msg, reply, newestFirst: false, page: 1, paged: false));
        return Html(await LayoutAsync(a.Title, sb.ToString(), null, a.Summary ?? MarkdownRenderer.ToPlainText(a.Content, 160, a.ContentType)));
    }

    [HttpPost("{tenant}/post/{id:long}/comment")]
    [Consumes("application/x-www-form-urlencoded")]
    public async Task<IActionResult> Comment(string tenant, long id, [FromForm] string? nickname, [FromForm] string? email, [FromForm] string? content, [FromForm] string? website, [FromForm] long? parentId)
    {
        var a = await Published().FirstOrDefaultAsync(x => x.ArticleId == id);
        if (a is null) return NotFound();
        var msg = a.AllowComment ? await SaveCommentAsync(id, parentId, nickname, email, content, website) : "invalid";
        return Redirect($"{Base}/post/{id}?msg={msg}#comments");
    }

    // ------------------------------------------------------------ 留言板（用 article_id = 0 的留言實作，審核、回覆、按讚與文章留言完全相同）
    [HttpGet("{tenant}/guestbook")]
    public async Task<IActionResult> Guestbook(string tenant, string? msg, long? reply, int page = 1)
    {
        var body = "<h2 class=\"heading\">留言板</h2><p class=\"meta\">歡迎留下你的想法。</p>"
                   + await CommentSectionAsync(0, $"{Base}/guestbook", $"{Base}/guestbook/comment", true, msg, reply, newestFirst: true, page: Math.Max(page, 1), paged: true);
        return Html(await LayoutAsync("留言板", body, null));
    }

    [HttpPost("{tenant}/guestbook/comment")]
    [Consumes("application/x-www-form-urlencoded")]
    public async Task<IActionResult> GuestbookComment(string tenant, [FromForm] string? nickname, [FromForm] string? email, [FromForm] string? content, [FromForm] string? website, [FromForm] long? parentId)
        => Redirect($"{Base}/guestbook?msg={await SaveCommentAsync(0, parentId, nickname, email, content, website)}#comments");

    /// <summary>新增留言或回覆；回傳要帶回頁面的訊息代碼。</summary>
    private static string Truncate(string s, int n) => s.Length > n ? s[..n] : s;

    private async Task<string> SaveCommentAsync(long articleId, long? parentId, string? nickname, string? email, string? content, string? website)
    {
        if (!string.IsNullOrEmpty(website)) return "ok";                              // 蜜罐被填：假裝成功，不寫入
        nickname = nickname?.Trim(); content = content?.Trim(); email = email?.Trim();
        if (string.IsNullOrEmpty(nickname) || nickname.Length > 50 || string.IsNullOrEmpty(content) || content.Length > 1000 || email is { Length: > 100 }) return "invalid";

        BlogComment? parent = null;
        if (parentId is not null)
        {
            parent = await _db.Comments.AsNoTracking().FirstOrDefaultAsync(c => c.CommentId == parentId && c.ArticleId == articleId && c.Status == "1");
            if (parent is null) return "invalid";                                      // 只能回覆同一處、已顯示的留言
        }

        var ip = HttpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";
        if (await _db.Blocks.AsNoTracking().AnyAsync(b => (b.Kind == "ip" && b.Value == ip) || (b.Kind == "nickname" && b.Value == nickname))) return "blocked";

        // 同一個 IP 10 分鐘內最多 5 則
        var key = $"blog:comment:{Tenant.TenantId}:{ip}";
        var count = await _cache.GetAsync<int?>(key) ?? 0;
        if (count >= 5) return "toomany";
        await _cache.SetAsync(key, count + 1, TimeSpan.FromMinutes(10));

        _db.Comments.Add(new BlogComment
        {
            ArticleId = articleId, ParentId = parent?.CommentId, MainId = parent is null ? null : parent.MainId ?? parent.CommentId,
            Nickname = nickname, Email = string.IsNullOrEmpty(email) ? null : email, Content = content, Ip = ip, UserAgent = Truncate(Request.Headers.UserAgent.ToString(), 300), Status = _requireApproval ? "0" : "1"
        });
        await _db.SaveChangesAsync();
        return _requireApproval ? "pending" : "ok";
    }

    /// <summary>按讚：不需登入，同一個 IP 對同一則留言 24 小時內只算一次。</summary>
    [HttpPost("{tenant}/like/{id:long}")]
    public async Task<IActionResult> Like(string tenant, long id)
    {
        var c = await _db.Comments.AsNoTracking().FirstOrDefaultAsync(x => x.CommentId == id && x.Status == "1");
        if (c is null) return NotFound();
        var back = c.ArticleId == 0 ? $"{Base}/guestbook" : $"{Base}/post/{c.ArticleId}";
        var ip = HttpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";
        var key = $"blog:like:{Tenant.TenantId}:{id}:{ip}";
        if (await _cache.ExistsAsync(key)) return Redirect($"{back}?msg=liked#c{id}");
        await _cache.SetAsync(key, 1, TimeSpan.FromHours(24));
        await _db.Comments.Where(x => x.CommentId == id).ExecuteUpdateAsync(s => s.SetProperty(x => x.LikeNum, x => x.LikeNum + 1));
        return Redirect($"{back}#c{id}");
    }

    /// <summary>留言區塊（文章與留言板共用）：巢狀回覆、按讚、站長標記、留言表單。</summary>
    private async Task<string> CommentSectionAsync(long articleId, string pageUrl, string postUrl, bool allow, string? msg, long? reply, bool newestFirst, int page, bool paged)
    {
        var all = await _db.Comments.AsNoTracking().Where(c => c.ArticleId == articleId && c.Status == "1").OrderBy(c => c.CommentId).Take(2000).ToListAsync();
        var tops = all.Where(c => c.ParentId is null).ToList();
        if (newestFirst) tops.Reverse();
        var totalTop = tops.Count;
        if (paged) tops = tops.Skip((page - 1) * PageSize).Take(PageSize).ToList();
        var names = all.ToDictionary(c => c.CommentId, c => c.Nickname);

        var sb = new StringBuilder($"<section id=\"comments\"><h3>留言（{all.Count}）</h3>");
        void Item(BlogComment c, bool isReply)
        {
            sb.Append($"<div class=\"comment{(isReply ? " reply" : "")}\" id=\"c{c.CommentId}\"><b>{E(c.Nickname)}</b>{(c.IsAuthor ? " <span class=\"pin author\">站長</span>" : "")} <span class=\"meta\">{Date(c.CreateTime)}</span>");
            if (isReply && c.ParentId is not null && c.ParentId != c.MainId && names.TryGetValue(c.ParentId.Value, out var pn)) sb.Append($"<div class=\"meta\">回覆 @{E(pn)}</div>");
            sb.Append($"<p>{E(c.Content).Replace("\n", "<br>")}</p><div class=\"actions\"><form method=\"post\" action=\"{Base}/like/{c.CommentId}\"><button class=\"like\">👍 {c.LikeNum}</button></form>");
            if (allow) sb.Append($"<a href=\"{pageUrl}?reply={c.CommentId}#cform\">回覆</a>");
            sb.Append("</div></div>");                                                 // 關閉 actions 與這則留言
        }
        foreach (var top in tops)
        {
            sb.Append("<div class=\"thread\">");                                     // 一則頂層留言與它底下的所有回覆
            Item(top, false);
            foreach (var r in all.Where(x => x.MainId == top.CommentId)) Item(r, true);
            sb.Append("</div>");
        }
        if (totalTop == 0) sb.Append("<p class=\"meta\">還沒有留言，來當第一個吧。</p>");
        if (paged && totalTop > PageSize)
        {
            var pages = (int)Math.Ceiling(totalTop / (double)PageSize);
            sb.Append("<nav class=\"pager\">");
            if (page > 1) sb.Append($"<a href=\"{pageUrl}?page={page - 1}#comments\">« 上一頁</a>");
            sb.Append($"<span>第 {page} / {pages} 頁</span>");
            if (page < pages) sb.Append($"<a href=\"{pageUrl}?page={page + 1}#comments\">下一頁 »</a>");
            sb.Append("</nav>");
        }
        sb.Append(msg switch
        {
            "ok" => "<p class=\"notice ok\">留言已送出，謝謝。</p>",
            "pending" => "<p class=\"notice ok\">留言已送出，審核通過後會顯示。</p>",
            "blocked" => "<p class=\"notice err\">目前無法送出留言。</p>",
            "toomany" => "<p class=\"notice err\">留言太頻繁，請稍後再試。</p>",
            "invalid" => "<p class=\"notice err\">請填寫暱稱與留言內容（暱稱最長 50 字、留言最長 1000 字）。</p>",
            "liked" => "<p class=\"notice ok\">你已經按過讚了。</p>",
            _ => ""
        });
        if (allow)
        {
            var target = reply is null ? null : all.FirstOrDefault(c => c.CommentId == reply);
            sb.Append($"<form method=\"post\" action=\"{postUrl}\" class=\"cform\" id=\"cform\">");
            if (target is not null) sb.Append($"<div class=\"meta\">回覆 @{E(target.Nickname)} <a href=\"{pageUrl}#cform\">取消回覆</a></div><input type=\"hidden\" name=\"parentId\" value=\"{target.CommentId}\">");
            sb.Append("<input name=\"nickname\" maxlength=\"50\" placeholder=\"暱稱\" required>");
            sb.Append("<input name=\"email\" type=\"email\" maxlength=\"100\" placeholder=\"電子郵件（選填，不會公開）\">");
            sb.Append("<textarea name=\"content\" maxlength=\"1000\" rows=\"4\" placeholder=\"留言內容\" required></textarea>");
            sb.Append("<input name=\"website\" class=\"hp\" tabindex=\"-1\" autocomplete=\"off\" aria-hidden=\"true\">");      // 蜜罐：真人看不到，機器人會填
            sb.Append("<button>送出留言</button>").Append(_requireApproval ? "<span class=\"meta\"> 留言需經審核才會顯示</span>" : "").Append("</form>");
        }
        else sb.Append("<p class=\"meta\">這篇文章已關閉留言。</p>");
        return sb.Append("</section>").ToString();
    }

    // ------------------------------------------------------------ 隨筆
    [HttpGet("{tenant}/essays")]
    public async Task<IActionResult> Essays(string tenant, int page = 1)
    {
        page = Math.Max(page, 1);
        var query = _db.Essays.AsNoTracking().Where(e => e.Status == "1");
        var total = await query.CountAsync();
        var rows = await query.OrderByDescending(e => e.Pinned).ThenByDescending(e => e.PublishTime).Skip((page - 1) * PageSize).Take(PageSize).ToListAsync();
        var sb = new StringBuilder("<h2 class=\"heading\">隨筆</h2>");
        if (rows.Count == 0) sb.Append("<p class=\"empty\">還沒有隨筆。</p>");
        foreach (var e in rows)
            sb.Append($"<article class=\"card essay\"><div class=\"meta\">{(e.Pinned ? "<span class=\"pin\">置頂</span>" : "")}{Date(e.PublishTime)}</div><div class=\"content\">{MarkdownRenderer.ToHtml(e.Content)}</div></article>");
        var pages = (int)Math.Ceiling(total / (double)PageSize);
        if (pages > 1)
        {
            sb.Append("<nav class=\"pager\">");
            if (page > 1) sb.Append($"<a href=\"{Base}/essays?page={page - 1}\">« 上一頁</a>");
            sb.Append($"<span>第 {page} / {pages} 頁</span>");
            if (page < pages) sb.Append($"<a href=\"{Base}/essays?page={page + 1}\">下一頁 »</a>");
            sb.Append("</nav>");
        }
        return Html(await LayoutAsync("隨筆", sb.ToString(), null));
    }

    [HttpGet("{tenant}/feed.xml")]
    public async Task<IActionResult> Feed(string tenant)
    {
        var rows = await Published().OrderByDescending(a => a.PublishTime).Take(20)
            .Select(a => new { a.ArticleId, a.Title, a.Summary, a.PublishTime, a.ContentType, Excerpt = a.Summary == null ? a.Content.Substring(0, Math.Min(a.Content.Length, 1200)) : "" }).ToListAsync();
        var origin = $"{Request.Scheme}://{Request.Host}";
        var channel = new XElement("channel", new XElement("title", Tenant.TenantName), new XElement("link", origin + Base), new XElement("description", Tenant.TenantName + " 的部落格"));
        foreach (var a in rows)
            channel.Add(new XElement("item", new XElement("title", a.Title), new XElement("link", $"{origin}{Base}/post/{a.ArticleId}"),
                new XElement("guid", $"{origin}{Base}/post/{a.ArticleId}"),
                new XElement("pubDate", (a.PublishTime ?? DateTime.UtcNow).ToString("R", CultureInfo.InvariantCulture)),
                new XElement("description", a.Summary ?? MarkdownRenderer.ToPlainText(a.Excerpt, 160, a.ContentType))));
        var xml = new XDocument(new XDeclaration("1.0", "utf-8", null), new XElement("rss", new XAttribute("version", "2.0"), channel));
        return Content(xml.Declaration + "\n" + xml.Root, "application/rss+xml; charset=utf-8");
    }

    // ------------------------------------------------------------ 版型
    // 只編碼 HTML 特殊字元（< > & " '），中文維持原文，頁面較小，搜尋引擎也讀得到
    private static readonly HtmlEncoder Encoder = HtmlEncoder.Create(global::System.Text.Unicode.UnicodeRanges.All);
    private static string E(string? s) => Encoder.Encode(s ?? "");
    private static string Date(DateTime? t) => t is null ? "" : DateTime.SpecifyKind(t.Value, DateTimeKind.Utc).ToLocalTime().ToString("yyyy-MM-dd");

    /// <summary>程式碼區塊：統一成 pre &gt; code、自動偵測語言上色、右上角「複製」按鈕。Quill 的程式碼區塊是 pre.ql-syntax（沒有 code 子元素）。</summary>
    private const string CodeScript = """
        document.querySelectorAll('.content pre').forEach(function(pre){
          var code=pre.querySelector('code');
          if(!code){code=document.createElement('code');code.textContent=pre.textContent;pre.textContent='';pre.appendChild(code);}
          try{window.hljs&&hljs.highlightElement(code);}catch(e){}
          var b=document.createElement('button');b.type='button';b.className='copy';b.textContent='複製';
          b.onclick=function(){var done=function(){b.textContent='已複製';setTimeout(function(){b.textContent='複製'},1500)};
            if(navigator.clipboard){navigator.clipboard.writeText(code.textContent).then(done)}else{var r=document.createRange();r.selectNodeContents(code);var s=getSelection();s.removeAllRanges();s.addRange(r);document.execCommand('copy');s.removeAllRanges();done();}};
          pre.appendChild(b);
        });
        """;

    private async Task<string> LayoutAsync(string title, string body, string? q, string? description = null)
    {
        var cats = await (from c in _db.Categories.AsNoTracking()
                          select new { c.CategoryId, c.CategoryName, c.OrderNum, N = _db.Articles.Count(a => a.CategoryId == c.CategoryId && a.Status == "1") })
                         .OrderBy(c => c.OrderNum).ThenBy(c => c.CategoryId).ToListAsync();
        var tags = await (from t in _db.Tags.AsNoTracking()
                          select new { t.TagId, t.TagName, N = _db.ArticleTags.Count(x => x.TagId == t.TagId) }).Where(t => t.N > 0).OrderByDescending(t => t.N).Take(30).ToListAsync();
        var links = await _db.Links.AsNoTracking().Where(l => l.Status == "0").OrderBy(l => l.OrderNum).ThenBy(l => l.LinkId).Take(50).ToListAsync();
        var site = Tenant.TenantName;
        var sb = new StringBuilder();
        sb.Append("<!DOCTYPE html><html lang=\"zh-Hant\"><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width,initial-scale=1\">");
        sb.Append($"<title>{E(string.IsNullOrEmpty(title) ? site : title + " - " + site)}</title>");
        if (!string.IsNullOrWhiteSpace(description)) sb.Append($"<meta name=\"description\" content=\"{E(description.Length > 160 ? description[..160] : description)}\">");
        sb.Append($"<link rel=\"alternate\" type=\"application/rss+xml\" title=\"{E(site)}\" href=\"{Base}/feed.xml\">{(body.Contains("<pre") ? "<link rel=\"stylesheet\" href=\"/blog/assets/hljs-light.css\">" : "")}<style>{Css}</style></head><body>");
        sb.Append($"<header><div class=\"wrap\"><a class=\"brand\" href=\"{Base}\">{E(site)}</a>");
        sb.Append($"<nav class=\"nav\"><a href=\"{Base}\">首頁</a><a href=\"{Base}/essays\">隨筆</a><a href=\"{Base}/guestbook\">留言板</a></nav>");
        sb.Append($"<form action=\"{Base}\" method=\"get\"><input name=\"q\" value=\"{E(q)}\" placeholder=\"搜尋文章\"></form></div></header>");
        sb.Append("<div class=\"wrap layout\"><main>").Append(body).Append("</main><aside>");
        if (cats.Count > 0) sb.Append("<h4>分類</h4><ul>").Append(string.Concat(cats.Select(c => $"<li><a href=\"{Base}?category={c.CategoryId}\">{E(c.CategoryName)}</a> <span>{c.N}</span></li>"))).Append("</ul>");
        if (tags.Count > 0) sb.Append("<h4>標籤</h4><div class=\"tags\">").Append(string.Concat(tags.Select(t => $"<a href=\"{Base}?tag={t.TagId}\">#{E(t.TagName)}</a>"))).Append("</div>");
        if (links.Count > 0)
            sb.Append("<h4>友情連結</h4><ul class=\"links\">").Append(string.Concat(links.Select(l =>
                $"<li><a href=\"{E(l.Url)}\" target=\"_blank\" rel=\"noopener noreferrer nofollow\" title=\"{E(l.Description)}\">"
                + (!string.IsNullOrEmpty(l.Logo) && MarkdownRenderer.IsSafe(l.Logo) ? $"<img src=\"{E(l.Logo)}\" alt=\"\" loading=\"lazy\"> " : "") + E(l.LinkName) + "</a></li>"))).Append("</ul>");
        sb.Append($"<h4>訂閱</h4><p><a href=\"{Base}/feed.xml\">RSS</a></p></aside></div>");
        sb.Append($"<footer>© {DateTime.Now.Year} {E(site)}</footer>");
        if (body.Contains("<pre"))                                                  // 有程式碼區塊才載入上色與複製按鈕
            sb.Append("<script src=\"/blog/assets/highlight.min.js\"></script><script>" + CodeScript + "</script>");
        sb.Append("</body></html>");
        return sb.ToString();
    }

    private const string Css = """
        *{box-sizing:border-box}body{margin:0;font:16px/1.75 -apple-system,"Segoe UI","Microsoft JhengHei",sans-serif;color:#2c3e50;background:#f5f6f8}
        a{color:#2f6fed;text-decoration:none}a:hover{text-decoration:underline}.wrap{max-width:1040px;margin:0 auto;padding:0 16px}
        header{background:#fff;border-bottom:1px solid #e6e8eb}header .wrap{display:flex;align-items:center;justify-content:space-between;height:60px;gap:12px}
        .brand{font-size:20px;font-weight:700;color:#2c3e50}header input{padding:6px 12px;border:1px solid #d5d9de;border-radius:18px;width:180px}
        .layout{display:flex;gap:24px;padding-top:24px;padding-bottom:24px;align-items:flex-start}main{flex:1;min-width:0}aside{width:230px;background:#fff;border-radius:8px;padding:8px 16px 16px}
        aside h4{margin:14px 0 6px}aside ul{list-style:none;padding:0;margin:0}aside li{display:flex;justify-content:space-between}aside li span{color:#98a2ad}
        .card,.post,#comments{background:#fff;border-radius:8px;padding:18px 22px;margin-bottom:16px}.card h2{margin:0 0 4px;font-size:20px}.card h2 a{color:#2c3e50}.card p{margin:8px 0 0;color:#566573}
        .meta{color:#98a2ad;font-size:13px}.pin{background:#f56c6c;color:#fff;font-size:12px;padding:1px 6px;border-radius:3px;margin-right:6px}
        .cover{max-width:100%;border-radius:6px;margin:8px 0}.heading{margin:0 0 14px}.empty{text-align:center;color:#98a2ad;padding:40px 0}
        .post h1{margin:0 0 4px}.content{margin-top:16px;overflow-wrap:anywhere}.content img{max-width:100%}.content pre{background:#f0f2f5;padding:12px;border-radius:6px;overflow:auto}
        .content code{background:#f0f2f5;padding:1px 4px;border-radius:3px}.content pre code{background:none;padding:0}.content blockquote{border-left:4px solid #d5d9de;margin:0;padding:0 14px;color:#566573}
        .content table{border-collapse:collapse}.content td,.content th{border:1px solid #d5d9de;padding:4px 10px}
        .tags a{display:inline-block;margin:4px 8px 0 0;font-size:14px}.pager{display:flex;justify-content:center;gap:18px;padding:8px}
        .comment{border-top:1px solid #eef0f2;padding:10px 0}.comment p{margin:4px 0}.cform{display:grid;gap:8px;margin-top:12px}
        .cform input,.cform textarea{padding:8px 12px;border:1px solid #d5d9de;border-radius:6px;font:inherit;width:100%}.cform button{justify-self:start;background:#2f6fed;color:#fff;border:0;border-radius:6px;padding:8px 20px;cursor:pointer}
        .hp{position:absolute;left:-9999px;height:0;opacity:0}.notice{padding:8px 12px;border-radius:6px}.ok{background:#e8f6ee;color:#1e7e4a}.err{background:#fdeceb;color:#c0392b}
        .nav{display:flex;gap:16px;flex:1;margin-left:20px}.nav a{color:#566573}.essay .content{margin-top:6px}.thread{border-top:1px solid #eef0f2;padding:6px 0}
        .comment.reply{margin-left:28px;border-left:3px solid #eef0f2;padding-left:12px}.comment{border:0;padding:6px 0}.actions{display:flex;gap:14px;align-items:center;font-size:13px}
        .actions form{margin:0}.like{background:none;border:1px solid #d5d9de;border-radius:12px;padding:0 10px;cursor:pointer;color:#566573}.author{background:#2f6fed}
        .links{list-style:none;padding:0;margin:0}.links li{margin:4px 0}.links img{width:16px;height:16px;vertical-align:-3px;border-radius:3px}.files ul{padding-left:20px}
        pre{position:relative;background:#f6f8fa;border-radius:6px;padding:12px 14px;overflow:auto;font-size:13.5px;line-height:1.5}pre code.hljs{background:none;padding:0}.copy{position:absolute;top:6px;right:6px;border:1px solid #d5d9de;background:#fff;border-radius:4px;font-size:12px;padding:1px 8px;cursor:pointer;opacity:.0;transition:opacity .15s}pre:hover .copy{opacity:1}
        .ql-align-center{text-align:center}.ql-align-right{text-align:right}.ql-align-justify{text-align:justify}
        .ql-indent-1{padding-left:3em}.ql-indent-2{padding-left:6em}.ql-indent-3{padding-left:9em}.ql-size-large{font-size:1.4em}.ql-size-huge{font-size:2em}.ql-size-small{font-size:.8em}
        footer{text-align:center;color:#98a2ad;padding:20px;font-size:13px}@media(max-width:760px){.layout{flex-direction:column}aside{width:100%}}
        """;
}

/// <summary>標記不需要租戶篩選的動作（例如沒有租戶代碼的 /blog）。</summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class SkipTenantFilterAttribute : Attribute { }
