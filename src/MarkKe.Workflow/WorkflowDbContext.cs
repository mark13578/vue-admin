using Microsoft.EntityFrameworkCore;
using MarkKe.Common.Abstractions;

namespace MarkKe.Workflow;

public class WorkflowDbContext : DbContext
{
    private readonly ITenantContext? _tenant;
    public WorkflowDbContext(DbContextOptions<WorkflowDbContext> options, ITenantContext? tenant = null) : base(options) => _tenant = tenant;

    public long CurrentTenantId => _tenant?.TenantId ?? TenantConstants.DefaultTenantId;

    public DbSet<WfDefinition> Definitions => Set<WfDefinition>();
    public DbSet<WfInstance> Instances => Set<WfInstance>();
    public DbSet<WfNodeInst> NodeInsts => Set<WfNodeInst>();
    public DbSet<WfTask> Tasks => Set<WfTask>();
    public DbSet<WfLog> Logs => Set<WfLog>();
    public DbSet<WfDelegation> Delegations => Set<WfDelegation>();
    public DbSet<WfPhrase> Phrases => Set<WfPhrase>();
    public DbSet<WfSignature> Signatures => Set<WfSignature>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<WfDefinition>().HasQueryFilter(x => x.TenantId == CurrentTenantId);
        b.Entity<WfInstance>().HasQueryFilter(x => x.TenantId == CurrentTenantId);
        b.Entity<WfNodeInst>().HasQueryFilter(x => x.TenantId == CurrentTenantId);
        b.Entity<WfTask>().HasQueryFilter(x => x.TenantId == CurrentTenantId);
        b.Entity<WfLog>().HasQueryFilter(x => x.TenantId == CurrentTenantId);
        b.Entity<WfDelegation>().HasQueryFilter(x => x.TenantId == CurrentTenantId);
        b.Entity<WfPhrase>().HasQueryFilter(x => x.TenantId == CurrentTenantId);
        b.Entity<WfSignature>().HasQueryFilter(x => x.TenantId == CurrentTenantId);
        b.Entity<WfSignature>().HasIndex(x => new { x.TenantId, x.UserId }).IsUnique();
        b.Entity<WfDelegation>().HasIndex(x => new { x.TenantId, x.UserId });
        b.Entity<WfDefinition>().HasIndex(x => new { x.TenantId, x.Code, x.Version }).IsUnique();
        b.Entity<WfInstance>().HasIndex(x => new { x.TenantId, x.InitiatorId });
        b.Entity<WfInstance>().HasIndex(x => new { x.TenantId, x.BusinessKey });
        b.Entity<WfInstance>().HasIndex(x => x.ParentInstanceId);
        b.Entity<WfNodeInst>().HasIndex(x => new { x.InstanceId, x.Status });
        b.Entity<WfTask>().HasIndex(x => new { x.TenantId, x.AssigneeId, x.Status });
        b.Entity<WfTask>().HasIndex(x => x.InstanceId);
        b.Entity<WfLog>().HasIndex(x => x.InstanceId);
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess) { Stamp(); return base.SaveChanges(acceptAllChangesOnSuccess); }
    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default) { Stamp(); return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken); }

    private void Stamp()
    {
        var now = DateTime.UtcNow;
        foreach (var e in ChangeTracker.Entries<WfEntity>().Where(e => e.State == EntityState.Added))
        {
            if (e.Entity.TenantId == 0) e.Entity.TenantId = CurrentTenantId;
            e.Entity.CreateTime ??= now;
        }
    }
}
