using Microsoft.EntityFrameworkCore;
using MarkKe.Common.Abstractions;

namespace MarkKe.Notify;

/// <summary>通知模組自己的資料表，連到與 MarkKe 同一個資料庫；每個租戶只看得到自己的資料。</summary>
public class NotifyDbContext : DbContext
{
    private readonly ITenantContext? _tenant;

    public NotifyDbContext(DbContextOptions<NotifyDbContext> options, ITenantContext? tenant = null) : base(options) => _tenant = tenant;

    public long CurrentTenantId => _tenant?.TenantId ?? TenantConstants.DefaultTenantId;

    public DbSet<NotifyChannel> Channels => Set<NotifyChannel>();
    public DbSet<NotifyTemplate> Templates => Set<NotifyTemplate>();
    public DbSet<NotifyRule> Rules => Set<NotifyRule>();
    public DbSet<NotifyLog> Logs => Set<NotifyLog>();
    public DbSet<NotifyBinding> Bindings => Set<NotifyBinding>();
    public DbSet<NotifyInbox> Inbox => Set<NotifyInbox>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<NotifyChannel>().HasQueryFilter(x => x.TenantId == CurrentTenantId);
        b.Entity<NotifyTemplate>().HasQueryFilter(x => x.TenantId == CurrentTenantId);
        b.Entity<NotifyRule>().HasQueryFilter(x => x.TenantId == CurrentTenantId);
        b.Entity<NotifyLog>().HasQueryFilter(x => x.TenantId == CurrentTenantId);
        b.Entity<NotifyBinding>().HasQueryFilter(x => x.TenantId == CurrentTenantId);
        b.Entity<NotifyInbox>().HasQueryFilter(x => x.TenantId == CurrentTenantId);
        b.Entity<NotifyChannel>().HasIndex(x => new { x.TenantId, x.ChannelType }).IsUnique();
        b.Entity<NotifyTemplate>().HasIndex(x => new { x.TenantId, x.TemplateCode }).IsUnique();
        b.Entity<NotifyBinding>().HasIndex(x => new { x.TenantId, x.ChannelType, x.UserId });
        b.Entity<NotifyInbox>().HasIndex(x => new { x.TenantId, x.UserId });
    }

    // 新增資料時自動帶入目前租戶與建立時間，呼叫端不用每次記得設定
    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        Stamp();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        Stamp();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    private void Stamp()
    {
        var now = DateTime.UtcNow;
        foreach (var e in ChangeTracker.Entries().Where(e => e.State == EntityState.Added))
        {
            switch (e.Entity)
            {
                case NotifyEntity n: if (n.TenantId == 0) n.TenantId = CurrentTenantId; n.CreateTime ??= now; break;
                case NotifyLog l: if (l.TenantId == 0) l.TenantId = CurrentTenantId; l.CreateTime ??= now; break;
                case NotifyBinding bd: if (bd.TenantId == 0) bd.TenantId = CurrentTenantId; bd.CreateTime ??= now; break;
                case NotifyInbox i: if (i.TenantId == 0) i.TenantId = CurrentTenantId; i.CreateTime ??= now; break;
            }
        }
        foreach (var e in ChangeTracker.Entries().Where(e => e.State == EntityState.Modified && e.Entity is NotifyEntity))
            ((NotifyEntity)e.Entity).UpdateTime = now;
    }
}
