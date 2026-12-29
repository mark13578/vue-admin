using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace MarkKe.Data.Entities;

[Table("sys_role")]
public class SysRole : BaseEntity, ITenantEntity
{
    [Column("tenant_id")]
    public long TenantId { get; set; }

    [Key]
    [Column("role_id")]
    public long RoleId { get; set; }

    [Column("role_name")]
    [MaxLength(30)]
    public string RoleName { get; set; } = string.Empty;

    [Column("role_key")]
    [MaxLength(100)]
    public string RoleKey { get; set; } = string.Empty;

    [Column("role_sort")]
    public int RoleSort { get; set; }

    [Column("data_scope")]
    [MaxLength(1)]
    public string DataScope { get; set; } = "1";

    [Column("menu_check_strictly")]
    public bool MenuCheckStrictly { get; set; } = true;

    [Column("dept_check_strictly")]
    public bool DeptCheckStrictly { get; set; } = true;

    [Column("status")]
    [MaxLength(1)]
    [DefaultOnInsert("0")]
    public string Status { get; set; } = string.Empty;

    [Column("del_flag")]
    [MaxLength(1)]
    public string DelFlag { get; set; } = "0";

    [NotMapped]
    public bool Flag { get; set; }

    [NotMapped]
    public long[]? MenuIds { get; set; }

    [NotMapped]
    public long[]? DeptIds { get; set; }

    [NotMapped]
    public HashSet<string>? Permissions { get; set; }

    [NotMapped]
    public bool Admin => RoleId == 1L;
}
