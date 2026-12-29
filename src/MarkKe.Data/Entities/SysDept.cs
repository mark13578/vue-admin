using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace MarkKe.Data.Entities;

[Table("sys_dept")]
public class SysDept : BaseEntity, ITenantEntity
{
    [Column("tenant_id")]
    public long TenantId { get; set; }

    [Key]
    [Column("dept_id")]
    public long DeptId { get; set; }

    [Column("parent_id")]
    public long ParentId { get; set; }

    [Column("ancestors")]
    [MaxLength(50)]
    public string Ancestors { get; set; } = string.Empty;

    [Column("dept_name")]
    [MaxLength(30)]
    public string DeptName { get; set; } = string.Empty;

    [Column("order_num")]
    public int OrderNum { get; set; }

    [Column("leader")]
    [MaxLength(20)]
    public string? Leader { get; set; }

    [Column("phone")]
    [MaxLength(11)]
    public string? Phone { get; set; }

    [Column("email")]
    [MaxLength(50)]
    public string? Email { get; set; }

    [Column("status")]
    [MaxLength(1)]
    [DefaultOnInsert("0")]
    public string Status { get; set; } = string.Empty;

    [Column("del_flag")]
    [MaxLength(1)]
    public string DelFlag { get; set; } = "0";

    [NotMapped]
    public string? ParentName { get; set; }

    [NotMapped]
    public List<SysDept> Children { get; set; } = new();
}
