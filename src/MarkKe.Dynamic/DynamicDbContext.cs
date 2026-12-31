using Microsoft.EntityFrameworkCore;
using MarkKe.Common.Abstractions;

namespace MarkKe.Dynamic;

public class DynamicDbContext : DbContext
{
    private readonly ITenantContext? _tenant;
    public DynamicDbContext(DbContextOptions<DynamicDbContext> options, ITenantContext? tenant = null) : base(options) => _tenant = tenant;
    public long CurrentTenantId => _tenant?.TenantId ?? TenantConstants.DefaultTenantId;

    public DbSet<DynForm> Forms => Set<DynForm>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<DynForm>().HasQueryFilter(x => x.TenantId == CurrentTenantId);
        b.Entity<DynForm>().HasIndex(x => new { x.TenantId, x.Code }).IsUnique();
    }

    public override Task<int> SaveChangesAsync(CancellationToken ct = default)
    {
        foreach (var e in ChangeTracker.Entries<DynForm>())
            if (e.State == EntityState.Added) { e.Entity.TenantId = CurrentTenantId; e.Entity.CreateTime ??= DateTime.UtcNow; }
        return base.SaveChangesAsync(ct);
    }
}
