using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using System.Text.Json.Serialization;

namespace MarkKe.Data.Entities;

[Table("sys_user")]
public class SysUser : BaseEntity, ITenantEntity
{
    [Column("tenant_id")]
    public long TenantId { get; set; }

    [Key]
    [Column("user_id")]
    public long UserId { get; set; }

    [Column("dept_id")]
    public long? DeptId { get; set; }

    [Column("user_name")]
    [MaxLength(30)]
    public string UserName { get; set; } = string.Empty;

    [Column("nick_name")]
    [MaxLength(30)]
    public string NickName { get; set; } = string.Empty;

    [Column("user_type")]
    [MaxLength(2)]
    public string UserType { get; set; } = "00";

    [Column("email")]
    [MaxLength(50)]
    public string? Email { get; set; } = string.Empty;

    [Column("phonenumber")]
    [MaxLength(11)]
    public string? Phonenumber { get; set; } = string.Empty;

    [Column("sex")]
    [MaxLength(1)]
    public string Sex { get; set; } = "0";

    [Column("avatar")]
    [MaxLength(100)]
    public string Avatar { get; set; } = string.Empty;

    [Column("password")]
    [MaxLength(100)]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Password { get; set; } = string.Empty;

    [Column("status")]
    [MaxLength(1)]
    [DefaultOnInsert("0")]
    public string Status { get; set; } = string.Empty;

    [Column("del_flag")]
    [MaxLength(1)]
    public string DelFlag { get; set; } = "0";

    [Column("login_ip")]
    [MaxLength(128)]
    public string LoginIp { get; set; } = string.Empty;

    [Column("login_date")]
    public DateTime? LoginDate { get; set; }

    [Column("pwd_update_date")]
    public DateTime? PwdUpdateDate { get; set; }

    /// <summary>預留給未來 DC / RADIUS 認證來源（local / ad / radius）</summary>
    [Column("auth_source")]
    [MaxLength(20)]
    public string AuthSource { get; set; } = "local";

    /// <summary>預留給未來外部系統唯一識別碼（如 AD objectGUID）</summary>
    [Column("external_id")]
    [MaxLength(128)]
    public string? ExternalId { get; set; }

    [NotMapped]
    public SysDept? Dept { get; set; }

    [NotMapped]
    public List<SysRole> Roles { get; set; } = new();

    [NotMapped]
    public long[]? RoleIds { get; set; }

    [NotMapped]
    public long[]? PostIds { get; set; }

    [NotMapped]
    public long? RoleId { get; set; }

    [NotMapped]
    public bool Admin => UserId == 1L;
}
