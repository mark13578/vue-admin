using Microsoft.EntityFrameworkCore;
using MarkKe.Common.Abstractions;

namespace MarkKe.Dynamic;

public class DynamicDbContext : DbContext
{
    private readonly ITenantContext? _tenant;
    public DynamicDbContext(DbContextOptions<DynamicDbContext> options, ITenantContext? tenant = null) : base(options) => _tenant = tenant;
    public long CurrentTenantId => _tenant?.TenantId ?? TenantConstants.DefaultTenantId;

    public DbSet<DynForm> Forms => Set<DynForm>();
    public DbSet<DynChangeLog> ChangeLogs => Set<DynChangeLog>();
    public DbSet<DynSerial> Serials => Set<DynSerial>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<DynForm>().HasQueryFilter(x => x.TenantId == CurrentTenantId);
        b.Entity<DynForm>().HasIndex(x => new { x.TenantId, x.Code }).IsUnique();
        b.Entity<DynSerial>().HasIndex(x => new { x.TenantId, x.FormCode, x.Field, x.ScopeKey }).IsUnique();
        b.Entity<DynChangeLog>().HasQueryFilter(x => x.TenantId == CurrentTenantId);
        b.Entity<DynChangeLog>().HasIndex(x => new { x.TenantId, x.FormCode, x.RowId });
    }

    public override Task<int> SaveChangesAsync(CancellationToken ct = default)
    {
        foreach (var e in ChangeTracker.Entries<DynForm>())
            if (e.State == EntityState.Added) { e.Entity.TenantId = CurrentTenantId; e.Entity.CreateTime ??= DateTime.UtcNow; }
        foreach (var e in ChangeTracker.Entries<DynChangeLog>())
            if (e.State == EntityState.Added) { e.Entity.TenantId = CurrentTenantId; if (e.Entity.ChangeTime == default) e.Entity.ChangeTime = DateTime.UtcNow; }
        return base.SaveChangesAsync(ct);
    }
}
