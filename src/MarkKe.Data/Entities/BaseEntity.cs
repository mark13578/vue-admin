using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using System.Text.Json.Serialization;

namespace MarkKe.Data.Entities;

public abstract class BaseEntity
{
    [Column("create_by")]
    [MaxLength(64)]
    public string? CreateBy { get; set; }

    [Column("create_time")]
    public DateTime? CreateTime { get; set; }

    [Column("update_by")]
    [MaxLength(64)]
    public string? UpdateBy { get; set; }

    [Column("update_time")]
    public DateTime? UpdateTime { get; set; }

    [Column("remark")]
    [MaxLength(500)]
    public string? Remark { get; set; }

    [NotMapped]
    public Dictionary<string, object?> Params { get; set; } = new();
}
