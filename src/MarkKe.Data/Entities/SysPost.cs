using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace MarkKe.Data.Entities;

[Table("sys_post")]
public class SysPost : BaseEntity, ITenantEntity
{
    [Column("tenant_id")]
    public long TenantId { get; set; }

    [Key]
    [Column("post_id")]
    public long PostId { get; set; }

    [Column("post_code")]
    [MaxLength(64)]
    public string PostCode { get; set; } = string.Empty;

    [Column("post_name")]
    [MaxLength(50)]
    public string PostName { get; set; } = string.Empty;

    [Column("post_sort")]
    public int PostSort { get; set; }

    [Column("status")]
    [MaxLength(1)]
    [DefaultOnInsert("0")]
    public string Status { get; set; } = string.Empty;

    [NotMapped]
    public bool Flag { get; set; }
}
