using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.EntityFrameworkCore;
using MarkKe.Common.Abstractions;

namespace MarkKe.Storage;

/// <summary>檔案記錄。實體檔案在儲存位置（本機／FTP／R2），這裡記中繼資料與歸屬。</summary>
[Table("file_object")]
public class FileObject
{
    [Key, Column("file_id")] public long FileId { get; set; }
    [Column("tenant_id")] public long TenantId { get; set; }
    /// <summary>歸屬範圍，由使用的模組決定，例如 <c>dyn:order</c>（自訂表單 order）。權限依範圍判斷。</summary>
    [Column("scope"), MaxLength(80)] public string Scope { get; set; } = "";
    /// <summary>歸屬的資料編號與欄位；上傳後尚未存到資料上時為空（暫存，超過一天沒綁定會被清掉）。</summary>
    [Column("ref_id")] public long? RefId { get; set; }
    [Column("ref_field"), MaxLength(80)] public string? RefField { get; set; }
    [Column("file_name"), MaxLength(255)] public string FileName { get; set; } = "";
    [Column("storage"), MaxLength(10)] public string Storage { get; set; } = "local";
    [Column("storage_key"), MaxLength(400)] public string StorageKey { get; set; } = "";
    [Column("size")] public long Size { get; set; }
    [Column("content_type"), MaxLength(150)] public string? ContentType { get; set; }
    [Column("sha256"), MaxLength(64)] public string? Sha256 { get; set; }
    [Column("uploader_id")] public long? UploaderId { get; set; }
    [Column("uploader"), MaxLength(64)] public string? Uploader { get; set; }
    [Column("create_time")] public DateTime CreateTime { get; set; }
}

/// <summary>每個租戶一份的儲存設定（JSON，機密欄位明文存放於資料庫；請限制資料庫存取）。</summary>
[Table("file_storage_setting")]
public class StorageSetting
{
    [Key, Column("setting_id")] public long SettingId { get; set; }
    [Column("tenant_id")] public long TenantId { get; set; }
    [Column("config_json")] public string ConfigJson { get; set; } = "{}";
    [Column("update_by"), MaxLength(64)] public string? UpdateBy { get; set; }
    [Column("update_time")] public DateTime? UpdateTime { get; set; }
}

public class StorageDbContext : DbContext
{
    private readonly ITenantContext? _tenant;
    public StorageDbContext(DbContextOptions<StorageDbContext> options, ITenantContext? tenant = null) : base(options) => _tenant = tenant;
    public long CurrentTenantId => _tenant?.TenantId ?? TenantConstants.DefaultTenantId;

    public DbSet<FileObject> Files => Set<FileObject>();
    public DbSet<StorageSetting> Settings => Set<StorageSetting>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<FileObject>().HasQueryFilter(x => x.TenantId == CurrentTenantId);
        b.Entity<FileObject>().HasIndex(x => new { x.TenantId, x.Scope, x.RefId });
        b.Entity<StorageSetting>().HasQueryFilter(x => x.TenantId == CurrentTenantId);
        b.Entity<StorageSetting>().HasIndex(x => x.TenantId).IsUnique();
    }

    public override Task<int> SaveChangesAsync(CancellationToken ct = default)
    {
        foreach (var e in ChangeTracker.Entries<FileObject>()) if (e.State == EntityState.Added) { e.Entity.TenantId = CurrentTenantId; if (e.Entity.CreateTime == default) e.Entity.CreateTime = DateTime.UtcNow; }
        foreach (var e in ChangeTracker.Entries<StorageSetting>()) if (e.State == EntityState.Added) e.Entity.TenantId = CurrentTenantId;
        return base.SaveChangesAsync(ct);
    }
}
