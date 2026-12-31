using MarkKe.Common.Abstractions;
using Microsoft.Extensions.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using MarkKe.Data;
using MarkKe.Framework.Extensions;

namespace MarkKe.Blog;

/// <summary>部落格模組進入點。</summary>
public class BlogExtension : IMarkKeExtension
{
    public string Name => "部落格";
    public string Version => "1.0.0";

    public void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        services.AddDbContext<BlogDbContext>((sp, o) => o.UseMarkKeDatabase(sp, configuration));
        services.AddSingleton(new PublicPathPrefix("/blog"));          // 前台頁面 /blog/... 不交給後台前端
        services.AddScoped<ITenantDataCleaner, BlogTenantCleaner>();
        services.AddHostedService<CommentRetentionService>();
        services.AddHttpClient("blog-r2");
        services.AddScoped<BlogStorageService>();
    }

    public async Task InitializeAsync(IServiceProvider services, CancellationToken ct)
    {
        await ExtensionTables.EnsureCreatedAsync(services.GetRequiredService<BlogDbContext>(), ct);

        // 後台選單路徑用 blogmgr，避免與前台公開網址 /blog 撞名（重新整理後台頁面時會被當成前台）
        await ExtensionMenus.EnsureAsync(services.GetRequiredService<MarkKeDbContext>(), parentMenuId: 0,
        [
            new ExtensionMenu
            {
                Name = "部落格", Type = "M", Path = "blogmgr", Icon = "education", Order = 9,
                Children =
                [
                    Page("文章管理", "article", "blog:article:list", "documentation", 1, ("文章查詢", "blog:article:query"), ("文章新增", "blog:article:add"), ("文章修改", "blog:article:edit"), ("文章刪除", "blog:article:remove")),
                    Page("分類管理", "category", "blog:category:list", "tree", 2, ("分類新增", "blog:category:add"), ("分類修改", "blog:category:edit"), ("分類刪除", "blog:category:remove")),
                    Page("標籤管理", "tag", "blog:tag:list", "list", 3, ("標籤新增", "blog:tag:add"), ("標籤刪除", "blog:tag:remove")),
                    Page("隨筆管理", "essay", "blog:essay:list", "edit", 4, ("隨筆新增", "blog:essay:add"), ("隨筆修改", "blog:essay:edit"), ("隨筆刪除", "blog:essay:remove")),
                    Page("留言管理", "comment", "blog:comment:list", "message", 5, ("留言審核與回覆", "blog:comment:edit"), ("留言刪除", "blog:comment:remove")),
                    Page("友情連結", "link", "blog:link:list", "link", 6, ("連結新增", "blog:link:add"), ("連結修改", "blog:link:edit"), ("連結刪除", "blog:link:remove")),
                    Page("檔案管理", "file", "blog:file:list", "upload", 7, ("檔案上傳", "blog:file:add"), ("檔案刪除", "blog:file:remove"), ("儲存設定", "blog:file:config")),
                ]
            }
        ], ct);
    }

    private static ExtensionMenu Page(string name, string path, string perms, string icon, int order, params (string Name, string Perms)[] buttons) => new()
    {
        Name = name, Type = "C", Path = path, Component = $"custom/blog/{path}/index", Perms = perms, Icon = icon, Order = order,
        Children = buttons.Select((b, i) => new ExtensionMenu { Name = b.Name, Type = "F", Perms = b.Perms, Order = i + 1 }).ToList()
    };
}

/// <summary>刪除租戶時清掉它的部落格資料。</summary>
public class BlogTenantCleaner : ITenantDataCleaner
{
    private readonly BlogDbContext _db;
    private readonly IConfiguration _config;
    private readonly Microsoft.AspNetCore.Hosting.IWebHostEnvironment _env;
    public BlogTenantCleaner(BlogDbContext db, IConfiguration config, Microsoft.AspNetCore.Hosting.IWebHostEnvironment env) { _db = db; _config = config; _env = env; }

    public async Task DeleteTenantDataAsync(long tenantId, CancellationToken ct = default)
    {
        await _db.Comments.IgnoreQueryFilters().Where(x => x.TenantId == tenantId).ExecuteDeleteAsync(ct);
        await _db.ArticleTags.IgnoreQueryFilters().Where(x => x.TenantId == tenantId).ExecuteDeleteAsync(ct);
        await _db.Articles.IgnoreQueryFilters().Where(x => x.TenantId == tenantId).ExecuteDeleteAsync(ct);
        await _db.Tags.IgnoreQueryFilters().Where(x => x.TenantId == tenantId).ExecuteDeleteAsync(ct);
        await _db.Categories.IgnoreQueryFilters().Where(x => x.TenantId == tenantId).ExecuteDeleteAsync(ct);
        await _db.Essays.IgnoreQueryFilters().Where(x => x.TenantId == tenantId).ExecuteDeleteAsync(ct);
        await _db.Links.IgnoreQueryFilters().Where(x => x.TenantId == tenantId).ExecuteDeleteAsync(ct);
        await _db.Settings.IgnoreQueryFilters().Where(x => x.TenantId == tenantId).ExecuteDeleteAsync(ct);
        await _db.Blocks.IgnoreQueryFilters().Where(x => x.TenantId == tenantId).ExecuteDeleteAsync(ct);
        await _db.Files.IgnoreQueryFilters().Where(x => x.TenantId == tenantId).ExecuteDeleteAsync(ct);
        // 實體檔案（上傳資料夾下 blog/<租戶編號>）
        var dir = Path.Combine(BlogFileAdminController.UploadRoot(_config, _env), "blog", tenantId.ToString());
        try { if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch (IOException) { /* 被占用就留著，不影響刪除租戶 */ }
    }
}

/// <summary>
/// 留言的個資保留期限：設定 <c>Blog:CommentRetentionDays</c>（天，預設 0 = 不清除）後，超過天數的留言會清掉 IP 與瀏覽器資訊（留言本身保留）。
/// 啟動時與之後每 6 小時檢查一次，涵蓋所有租戶。
/// </summary>
public sealed class CommentRetentionService : BackgroundService
{
    private readonly IServiceProvider _sp;
    private readonly IConfiguration _config;
    public CommentRetentionService(IServiceProvider sp, IConfiguration config) { _sp = sp; _config = config; }

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try { await PurgeAsync(ct); } catch (Exception) when (!ct.IsCancellationRequested) { /* 下一輪再試；資料庫尚未就緒等情況不影響網站 */ }
            try { await Task.Delay(TimeSpan.FromHours(6), ct); } catch (OperationCanceledException) { }
        }
    }

    public async Task<int> PurgeAsync(CancellationToken ct)
    {
        var days = _config.GetValue("Blog:CommentRetentionDays", 0);
        if (days <= 0) return 0;
        var cutoff = DateTime.UtcNow.AddDays(-days);
        var homes = new List<long> { TenantConstants.DefaultTenantId };
        if (_sp.GetService<MarkKe.Data.TenantConnectionRouter>() is { } router) homes.AddRange(router.DedicatedTenantIds);
        var total = 0;
        foreach (var home in homes)
        {
            using var scope = _sp.CreateScope();
            if (scope.ServiceProvider.GetRequiredService<ITenantContext>() is TenantContext tc) tc.Use(home);
            var db = scope.ServiceProvider.GetRequiredService<BlogDbContext>();
            total += await db.Comments.IgnoreQueryFilters().Where(c => c.CreateTime < cutoff && (c.Ip != null || c.UserAgent != null))
                .ExecuteUpdateAsync(s => s.SetProperty(c => c.Ip, (string?)null).SetProperty(c => c.UserAgent, (string?)null), ct);
        }
        return total;
    }
}
