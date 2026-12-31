using System.Collections.Concurrent;
using System.Reflection;
using Microsoft.EntityFrameworkCore;
using MarkKe.Common.Abstractions;
using MarkKe.Data.Entities;

namespace MarkKe.Data;

public class MarkKeDbContext : DbContext
{
    private readonly ITenantContext? _tenant;

    public MarkKeDbContext(DbContextOptions<MarkKeDbContext> options, ITenantContext? tenant = null) : base(options)
        => _tenant = tenant;

    /// <summary>目前租戶；沒有注入租戶內容時（例如工具程式）視為預設租戶。查詢過濾會參考此屬性。</summary>
    public long CurrentTenantId => _tenant?.TenantId ?? TenantConstants.DefaultTenantId;

    public DbSet<SysTenant> SysTenants => Set<SysTenant>();
    public DbSet<SysLoginPolicy> SysLoginPolicies => Set<SysLoginPolicy>();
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

    /// <summary>有 tenant_id 欄位的資料表（既有資料庫升級時也依此清單補欄位）。</summary>
    public static readonly string[] TenantScopedTables =
        ["sys_dept", "sys_user", "sys_post", "sys_role", "sys_notice", "sys_oper_log", "sys_logininfor", "sys_login_policy"];

    public static string TenantIndexName(string table) => "ix_" + table + "_tenant_id";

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

        ApplyTenantRules();
    }

    /// <summary>新增時自動填入目前租戶；寫入其他租戶的資料、或把既有資料改到別的租戶，一律拒絕。</summary>
    private void ApplyTenantRules()
    {
        var current = CurrentTenantId;
        foreach (var entry in ChangeTracker.Entries<ITenantEntity>())
        {
            if (entry.State == EntityState.Added)
            {
                if (entry.Entity.TenantId == 0) entry.Entity.TenantId = current;
                else if (entry.Entity.TenantId != current)
                    throw new InvalidOperationException($"不可寫入其他租戶的資料（目前租戶 {current}，資料租戶 {entry.Entity.TenantId}）");
            }
            else if (entry.State == EntityState.Modified)
            {
                var prop = entry.Property(e => e.TenantId);
                if (prop.IsModified && !Equals(prop.OriginalValue, prop.CurrentValue))
                    throw new InvalidOperationException("不可變更資料所屬的租戶");
            }
        }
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

    /// <summary>
    /// 資料庫裡的時間一律是 UTC（程式都用 DateTime.UtcNow 寫入），但 SQLite／MySQL 讀回來的 Kind 是 Unspecified，
    /// JSON 輸出時沒有 Z，前端會誤當成本地時間而差一個時區。讀出時標明是 UTC，API 就會輸出帶 Z 的時間。
    /// </summary>
    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        configurationBuilder.Properties<DateTime>().HaveConversion<UtcDateTimeConverter>();
        configurationBuilder.Properties<DateTime?>().HaveConversion<NullableUtcDateTimeConverter>();
    }

    private sealed class UtcDateTimeConverter : Microsoft.EntityFrameworkCore.Storage.ValueConversion.ValueConverter<DateTime, DateTime>
    {
        public UtcDateTimeConverter() : base(v => v, v => DateTime.SpecifyKind(v, DateTimeKind.Utc)) { }
    }

    private sealed class NullableUtcDateTimeConverter : Microsoft.EntityFrameworkCore.Storage.ValueConversion.ValueConverter<DateTime?, DateTime?>
    {
        public NullableUtcDateTimeConverter() : base(v => v, v => v.HasValue ? DateTime.SpecifyKind(v.Value, DateTimeKind.Utc) : v) { }
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        // 租戶：這些資料表的每個查詢自動加上 tenant_id 條件。
        // 選單、字典、參數、排程、程式碼產生器與租戶本身屬於全域（所有租戶共用）。
        modelBuilder.Entity<SysDept>().HasQueryFilter(x => x.TenantId == CurrentTenantId);
        modelBuilder.Entity<SysUser>().HasQueryFilter(x => x.TenantId == CurrentTenantId);
        modelBuilder.Entity<SysPost>().HasQueryFilter(x => x.TenantId == CurrentTenantId);
        modelBuilder.Entity<SysRole>().HasQueryFilter(x => x.TenantId == CurrentTenantId);
        modelBuilder.Entity<SysNotice>().HasQueryFilter(x => x.TenantId == CurrentTenantId);
        modelBuilder.Entity<SysOperLog>().HasQueryFilter(x => x.TenantId == CurrentTenantId);
        modelBuilder.Entity<SysLogininfor>().HasQueryFilter(x => x.TenantId == CurrentTenantId);
        modelBuilder.Entity<SysLoginPolicy>().HasQueryFilter(x => x.TenantId == CurrentTenantId);
        foreach (var table in TenantScopedTables)
        {
            var type = modelBuilder.Model.GetEntityTypes().First(e => e.GetTableName() == table).ClrType;
            modelBuilder.Entity(type).HasIndex(nameof(ITenantEntity.TenantId)).HasDatabaseName(TenantIndexName(table));
        }
        modelBuilder.Entity<SysTenant>().HasIndex(x => x.TenantCode).IsUnique();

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
