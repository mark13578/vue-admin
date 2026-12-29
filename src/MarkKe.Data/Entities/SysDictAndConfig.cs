using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace MarkKe.Data.Entities;

[Table("sys_dict_type")]
public class SysDictType : BaseEntity
{
    [Key]
    [Column("dict_id")]
    public long DictId { get; set; }

    [Column("dict_name")]
    [MaxLength(100)]
    public string DictName { get; set; } = string.Empty;

    [Column("dict_type")]
    [MaxLength(100)]
    public string DictType { get; set; } = string.Empty;

    [Column("status")]
    [MaxLength(1)]
    [DefaultOnInsert("0")]
    public string Status { get; set; } = string.Empty;
}

[Table("sys_dict_data")]
public class SysDictData : BaseEntity
{
    [Key]
    [Column("dict_code")]
    public long DictCode { get; set; }

    [Column("dict_sort")]
    public int DictSort { get; set; }

    [Column("dict_label")]
    [MaxLength(100)]
    public string DictLabel { get; set; } = string.Empty;

    [Column("dict_value")]
    [MaxLength(100)]
    public string DictValue { get; set; } = string.Empty;

    [Column("dict_type")]
    [MaxLength(100)]
    public string DictType { get; set; } = string.Empty;

    [Column("css_class")]
    [MaxLength(100)]
    public string? CssClass { get; set; }

    [Column("list_class")]
    [MaxLength(100)]
    public string? ListClass { get; set; }

    [Column("is_default")]
    [MaxLength(1)]
    public string IsDefault { get; set; } = "N";

    [Column("status")]
    [MaxLength(1)]
    [DefaultOnInsert("0")]
    public string Status { get; set; } = string.Empty;
}

[Table("sys_config")]
public class SysConfig : BaseEntity
{
    [Key]
    [Column("config_id")]
    public int ConfigId { get; set; }

    [Column("config_name")]
    [MaxLength(100)]
    public string ConfigName { get; set; } = string.Empty;

    [Column("config_key")]
    [MaxLength(100)]
    public string ConfigKey { get; set; } = string.Empty;

    [Column("config_value")]
    [MaxLength(500)]
    public string ConfigValue { get; set; } = string.Empty;

    [Column("config_type")]
    [MaxLength(1)]
    [DefaultOnInsert("N")]
    public string ConfigType { get; set; } = string.Empty;
}

[Table("sys_notice")]
public class SysNotice : BaseEntity, ITenantEntity
{
    [Column("tenant_id")]
    public long TenantId { get; set; }

    [Key]
    [Column("notice_id")]
    public int NoticeId { get; set; }

    [Column("notice_title")]
    [MaxLength(50)]
    public string NoticeTitle { get; set; } = string.Empty;

    [Column("notice_type")]
    [MaxLength(1)]
    [DefaultOnInsert("1")]
    public string NoticeType { get; set; } = string.Empty;

    [Column("notice_content")]
    public string? NoticeContent { get; set; }

    [Column("status")]
    [MaxLength(1)]
    [DefaultOnInsert("0")]
    public string Status { get; set; } = string.Empty;
}

[Table("sys_notice_read")]
public class SysNoticeRead
{
    [Key]
    [Column("read_id")]
    public long ReadId { get; set; }

    [Column("notice_id")]
    public int NoticeId { get; set; }

    [Column("user_id")]
    public long UserId { get; set; }

    [Column("read_time")]
    public DateTime ReadTime { get; set; }
}
