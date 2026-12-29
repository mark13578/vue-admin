using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace MarkKe.Data.Entities;

[Table("sys_menu")]
public class SysMenu : BaseEntity
{
    [Key]
    [Column("menu_id")]
    public long MenuId { get; set; }

    [Column("menu_name")]
    [MaxLength(50)]
    public string MenuName { get; set; } = string.Empty;

    [Column("parent_id")]
    public long ParentId { get; set; }

    [Column("order_num")]
    public int OrderNum { get; set; }

    [Column("path")]
    [MaxLength(200)]
    public string Path { get; set; } = string.Empty;

    [Column("component")]
    [MaxLength(255)]
    public string? Component { get; set; }

    [Column("query")]
    [MaxLength(255)]
    public string? Query { get; set; }

    [Column("route_name")]
    [MaxLength(50)]
    public string RouteName { get; set; } = string.Empty;

    [Column("is_frame")]
    public int IsFrame { get; set; } = 1;

    [Column("is_cache")]
    public int IsCache { get; set; } = 0;

    [Column("menu_type")]
    [MaxLength(1)]
    public string MenuType { get; set; } = string.Empty;

    [Column("visible")]
    [MaxLength(1)]
    [DefaultOnInsert("0")]
    public string Visible { get; set; } = string.Empty;

    [Column("status")]
    [MaxLength(1)]
    [DefaultOnInsert("0")]
    public string Status { get; set; } = string.Empty;

    [Column("perms")]
    [MaxLength(100)]
    public string? Perms { get; set; }

    [Column("icon")]
    [MaxLength(100)]
    public string Icon { get; set; } = "#";

    [NotMapped]
    public string? ParentName { get; set; }

    [NotMapped]
    public List<SysMenu> Children { get; set; } = new();
}
