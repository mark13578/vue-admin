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
        services.AddDbContext<BlogDbContext>(o => o.UseMarkKeDatabase(configuration));
        services.AddSingleton(new PublicPathPrefix("/blog"));          // 前台頁面 /blog/... 不交給後台前端
        services.AddScoped<ITenantDataCleaner, BlogTenantCleaner>();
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
                    Page("留言管理", "comment", "blog:comment:list", "message", 4, ("留言審核", "blog:comment:edit"), ("留言刪除", "blog:comment:remove")),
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
    public BlogTenantCleaner(BlogDbContext db) => _db = db;

    public async Task DeleteTenantDataAsync(long tenantId, CancellationToken ct = default)
    {
        await _db.Comments.IgnoreQueryFilters().Where(x => x.TenantId == tenantId).ExecuteDeleteAsync(ct);
        await _db.ArticleTags.IgnoreQueryFilters().Where(x => x.TenantId == tenantId).ExecuteDeleteAsync(ct);
        await _db.Articles.IgnoreQueryFilters().Where(x => x.TenantId == tenantId).ExecuteDeleteAsync(ct);
        await _db.Tags.IgnoreQueryFilters().Where(x => x.TenantId == tenantId).ExecuteDeleteAsync(ct);
        await _db.Categories.IgnoreQueryFilters().Where(x => x.TenantId == tenantId).ExecuteDeleteAsync(ct);
    }
}
