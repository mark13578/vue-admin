using System.Collections.Concurrent;
using System.Reflection;
using Microsoft.EntityFrameworkCore;
using MarkKe.Data.Entities;

namespace MarkKe.Data;

public class MarkKeDbContext : DbContext
{
    public MarkKeDbContext(DbContextOptions<MarkKeDbContext> options) : base(options) { }

    public DbSet<SysDept> SysDepts => Set<SysDept>();
    public DbSet<SysUser> SysUsers => Set<SysUser>();
    public DbSet<SysPost> SysPosts => Set<SysPost>();
    public DbSet<SysRole> SysRoles => Set<SysRole>();
    public DbSet<SysMenu> SysMenus => Set<SysMenu>();
    public DbSet<SysUserRole> SysUserRoles => Set<SysUserRole>();
    public DbSet<SysRoleMenu> SysRoleMenus => Set<SysRoleMenu>();
    public DbSet<SysRoleDept> SysRoleDepts => Set<SysRoleDept>();
    public DbSet<SysUserPost> SysUserPosts => Set<SysUserPost>();
    public DbSet<SysOperLog> SysOperLogs => Set<SysOperLog>();
    public DbSet<SysDictType> SysDictTypes => Set<SysDictType>();
    public DbSet<SysDictData> SysDictData => Set<SysDictData>();
    public DbSet<SysConfig> SysConfigs => Set<SysConfig>();
    public DbSet<SysLogininfor> SysLogininfors => Set<SysLogininfor>();
    public DbSet<SysJob> SysJobs => Set<SysJob>();
    public DbSet<SysJobLog> SysJobLogs => Set<SysJobLog>();
    public DbSet<SysNotice> SysNotices => Set<SysNotice>();
    public DbSet<SysNoticeRead> SysNoticeReads => Set<SysNoticeRead>();
    public DbSet<GenTable> GenTables => Set<GenTable>();
    public DbSet<GenTableColumn> GenTableColumns => Set<GenTableColumn>();

    private static readonly ConcurrentDictionary<Type, (PropertyInfo Prop, string Value)[]> DefaultMap = new();

    private static (PropertyInfo Prop, string Value)[] GetDefaults(Type t) => DefaultMap.GetOrAdd(t, static type =>
        type.GetProperties()
            .Where(p => p.PropertyType == typeof(string) && p.CanWrite)
            .Select(p => (Prop: p, Attr: p.GetCustomAttribute<DefaultOnInsertAttribute>()))
            .Where(x => x.Attr is not null)
            .Select(x => (x.Prop, x.Attr!.Value))
            .ToArray());

    private void ApplyInsertDefaults()
    {
        foreach (var entry in ChangeTracker.Entries().Where(e => e.State == EntityState.Added))
            foreach (var (prop, value) in GetDefaults(entry.Entity.GetType()))
                if (string.IsNullOrEmpty((string?)prop.GetValue(entry.Entity)))
                    prop.SetValue(entry.Entity, value);
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        ApplyInsertDefaults();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        ApplyInsertDefaults();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Entity<SysUserRole>().HasKey(x => new { x.UserId, x.RoleId });
        modelBuilder.Entity<SysRoleMenu>().HasKey(x => new { x.RoleId, x.MenuId });
        modelBuilder.Entity<SysRoleDept>().HasKey(x => new { x.RoleId, x.DeptId });
        modelBuilder.Entity<SysUserPost>().HasKey(x => new { x.UserId, x.PostId });

        modelBuilder.Entity<SysDictType>()
            .HasIndex(x => x.DictType)
            .IsUnique();

        modelBuilder.Entity<SysDictData>()
            .HasIndex(x => new { x.DictType, x.DictValue })
            .IsUnique();

        modelBuilder.Entity<SysNoticeRead>()
            .HasIndex(x => new { x.UserId, x.NoticeId })
            .IsUnique();

        modelBuilder.Entity<SysOperLog>().HasIndex(x => x.BusinessType);
        modelBuilder.Entity<SysOperLog>().HasIndex(x => x.Status);
        modelBuilder.Entity<SysOperLog>().HasIndex(x => x.OperTime);

        modelBuilder.Entity<SysLogininfor>().HasIndex(x => x.Status);
        modelBuilder.Entity<SysLogininfor>().HasIndex(x => x.LoginTime);
    }
}
