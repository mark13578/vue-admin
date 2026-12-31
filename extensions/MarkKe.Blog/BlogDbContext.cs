using Microsoft.EntityFrameworkCore;
using MarkKe.Common.Abstractions;

namespace MarkKe.Blog;

/// <summary>部落格自己的資料表，與 MarkKe 同一個資料庫，每個租戶一份獨立的部落格。</summary>
public class BlogDbContext : DbContext
{
    private readonly ITenantContext? _tenant;
    public BlogDbContext(DbContextOptions<BlogDbContext> options, ITenantContext? tenant = null) : base(options) => _tenant = tenant;

    public long CurrentTenantId => _tenant?.TenantId ?? TenantConstants.DefaultTenantId;

    public DbSet<BlogCategory> Categories => Set<BlogCategory>();
    public DbSet<BlogTag> Tags => Set<BlogTag>();
    public DbSet<BlogArticle> Articles => Set<BlogArticle>();
    public DbSet<BlogArticleTag> ArticleTags => Set<BlogArticleTag>();
    public DbSet<BlogComment> Comments => Set<BlogComment>();
    public DbSet<BlogEssay> Essays => Set<BlogEssay>();
    public DbSet<BlogLink> Links => Set<BlogLink>();
    public DbSet<BlogFile> Files => Set<BlogFile>();
    public DbSet<BlogBlock> Blocks => Set<BlogBlock>();
    public DbSet<BlogSetting> Settings => Set<BlogSetting>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<BlogCategory>().HasQueryFilter(x => x.TenantId == CurrentTenantId);
        b.Entity<BlogTag>().HasQueryFilter(x => x.TenantId == CurrentTenantId);
        b.Entity<BlogArticle>().HasQueryFilter(x => x.TenantId == CurrentTenantId);
        b.Entity<BlogArticleTag>().HasQueryFilter(x => x.TenantId == CurrentTenantId);
        b.Entity<BlogComment>().HasQueryFilter(x => x.TenantId == CurrentTenantId);
        b.Entity<BlogEssay>().HasQueryFilter(x => x.TenantId == CurrentTenantId);
        b.Entity<BlogLink>().HasQueryFilter(x => x.TenantId == CurrentTenantId);
        b.Entity<BlogFile>().HasQueryFilter(x => x.TenantId == CurrentTenantId);
        b.Entity<BlogBlock>().HasQueryFilter(x => x.TenantId == CurrentTenantId);
        b.Entity<BlogSetting>().HasQueryFilter(x => x.TenantId == CurrentTenantId);
        b.Entity<BlogEssay>().HasIndex(x => new { x.TenantId, x.Status, x.PublishTime });
        b.Entity<BlogArticleTag>().HasKey(x => new { x.ArticleId, x.TagId });
        b.Entity<BlogArticle>().HasIndex(x => new { x.TenantId, x.Status, x.PublishTime });
        b.Entity<BlogComment>().HasIndex(x => new { x.TenantId, x.ArticleId });
        b.Entity<BlogTag>().HasIndex(x => new { x.TenantId, x.TagName }).IsUnique();
        b.Entity<BlogCategory>().HasIndex(x => new { x.TenantId, x.CategoryName }).IsUnique();
    }

    // 新增資料時自動帶入目前租戶與建立時間
    public override int SaveChanges(bool acceptAllChangesOnSuccess) { Stamp(); return base.SaveChanges(acceptAllChangesOnSuccess); }
    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default) { Stamp(); return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken); }

    private void Stamp()
    {
        var now = DateTime.UtcNow;
        foreach (var e in ChangeTracker.Entries().Where(e => e.State == EntityState.Added))
        {
            switch (e.Entity)
            {
                case BlogEntity n: if (n.TenantId == 0) n.TenantId = CurrentTenantId; n.CreateTime ??= now; break;
                case BlogArticleTag t: if (t.TenantId == 0) t.TenantId = CurrentTenantId; break;
                case BlogComment c: if (c.TenantId == 0) c.TenantId = CurrentTenantId; c.CreateTime ??= now; break;
            }
        }
        foreach (var e in ChangeTracker.Entries().Where(e => e.State == EntityState.Modified && e.Entity is BlogEntity))
            ((BlogEntity)e.Entity).UpdateTime = now;
    }
}
