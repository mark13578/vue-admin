using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.EntityFrameworkCore;
using MarkKe.Common.Abstractions;

namespace MarkKe.Sample.Crm;

/// <summary>客戶資料表。<c>TenantId</c> 讓每個租戶只看得到自己的客戶。</summary>
[Table("crm_customer")]
public class CrmCustomer
{
    [Key, Column("customer_id")] public long CustomerId { get; set; }
    [Column("tenant_id")] public long TenantId { get; set; }
    [Column("customer_name"), MaxLength(100)] public string CustomerName { get; set; } = "";
    [Column("phone"), MaxLength(30)] public string? Phone { get; set; }
    [Column("email"), MaxLength(100)] public string? Email { get; set; }
    /// <summary>0 = 正常、1 = 停用。</summary>
    [Column("status"), MaxLength(1)] public string Status { get; set; } = "0";
    [Column("create_by"), MaxLength(64)] public string? CreateBy { get; set; }
    [Column("create_time")] public DateTime? CreateTime { get; set; }
    [Column("update_by"), MaxLength(64)] public string? UpdateBy { get; set; }
    [Column("update_time")] public DateTime? UpdateTime { get; set; }
    [Column("remark"), MaxLength(500)] public string? Remark { get; set; }
}

public class CrmDbContext : DbContext
{
    private readonly ITenantContext? _tenant;

    public CrmDbContext(DbContextOptions<CrmDbContext> options, ITenantContext? tenant = null) : base(options) => _tenant = tenant;

    /// <summary>目前請求所屬的租戶（查詢過濾器與新增資料都用它）。</summary>
    public long CurrentTenantId => _tenant?.TenantId ?? TenantConstants.DefaultTenantId;

    public DbSet<CrmCustomer> Customers => Set<CrmCustomer>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
        => modelBuilder.Entity<CrmCustomer>().HasQueryFilter(x => x.TenantId == CurrentTenantId);   // 自動只看目前租戶
}
