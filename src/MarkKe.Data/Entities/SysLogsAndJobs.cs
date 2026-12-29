using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace MarkKe.Data.Entities;

[Table("sys_oper_log")]
public class SysOperLog : ITenantEntity
{
    [Column("tenant_id")]
    public long TenantId { get; set; }

    [Key]
    [Column("oper_id")]
    public long OperId { get; set; }

    [Column("title")]
    [MaxLength(50)]
    public string Title { get; set; } = string.Empty;

    [Column("business_type")]
    public int BusinessType { get; set; }

    [Column("method")]
    [MaxLength(200)]
    public string Method { get; set; } = string.Empty;

    [Column("request_method")]
    [MaxLength(10)]
    public string RequestMethod { get; set; } = string.Empty;

    [Column("operator_type")]
    public int OperatorType { get; set; }

    [Column("oper_name")]
    [MaxLength(50)]
    public string OperName { get; set; } = string.Empty;

    [Column("dept_name")]
    [MaxLength(50)]
    public string DeptName { get; set; } = string.Empty;

    [Column("oper_url")]
    [MaxLength(255)]
    public string OperUrl { get; set; } = string.Empty;

    [Column("oper_ip")]
    [MaxLength(128)]
    public string OperIp { get; set; } = string.Empty;

    [Column("oper_location")]
    [MaxLength(255)]
    public string OperLocation { get; set; } = string.Empty;

    [Column("oper_param")]
    [MaxLength(2000)]
    public string OperParam { get; set; } = string.Empty;

    [Column("json_result")]
    [MaxLength(2000)]
    public string JsonResult { get; set; } = string.Empty;

    [Column("status")]
    public int Status { get; set; }

    [Column("error_msg")]
    [MaxLength(2000)]
    public string ErrorMsg { get; set; } = string.Empty;

    [Column("oper_time")]
    public DateTime? OperTime { get; set; }

    [Column("cost_time")]
    public long CostTime { get; set; }
}

[Table("sys_logininfor")]
public class SysLogininfor : ITenantEntity
{
    [Column("tenant_id")]
    public long TenantId { get; set; }

    [Key]
    [Column("info_id")]
    public long InfoId { get; set; }

    [Column("user_name")]
    [MaxLength(50)]
    public string UserName { get; set; } = string.Empty;

    [Column("ipaddr")]
    [MaxLength(128)]
    public string Ipaddr { get; set; } = string.Empty;

    [Column("login_location")]
    [MaxLength(255)]
    public string LoginLocation { get; set; } = string.Empty;

    [Column("browser")]
    [MaxLength(50)]
    public string Browser { get; set; } = string.Empty;

    [Column("os")]
    [MaxLength(50)]
    public string Os { get; set; } = string.Empty;

    [Column("status")]
    [MaxLength(1)]
    [DefaultOnInsert("0")]
    public string Status { get; set; } = string.Empty;

    [Column("msg")]
    [MaxLength(255)]
    public string Msg { get; set; } = string.Empty;

    [Column("login_time")]
    public DateTime? LoginTime { get; set; }
}

[Table("sys_job")]
public class SysJob : BaseEntity
{
    [Key]
    [Column("job_id")]
    public long JobId { get; set; }

    [Column("job_name")]
    [MaxLength(64)]
    public string JobName { get; set; } = string.Empty;

    [Column("job_group")]
    [MaxLength(64)]
    [DefaultOnInsert("DEFAULT")]
    public string JobGroup { get; set; } = string.Empty;

    [Column("invoke_target")]
    [MaxLength(500)]
    public string InvokeTarget { get; set; } = string.Empty;

    [Column("cron_expression")]
    [MaxLength(255)]
    public string CronExpression { get; set; } = string.Empty;

    [Column("misfire_policy")]
    [MaxLength(20)]
    public string MisfirePolicy { get; set; } = "3";

    [Column("concurrent")]
    [MaxLength(1)]
    public string Concurrent { get; set; } = "1";

    [Column("status")]
    [MaxLength(1)]
    [DefaultOnInsert("0")]
    public string Status { get; set; } = string.Empty;

    /// <summary>執行這個工作時所屬的租戶（工作本身是平台共用的，由平台管理員設定）。0 或未填代表預設租戶。</summary>
    [Column("tenant_id")]
    public long TenantId { get; set; }
}

[Table("sys_job_log")]
public class SysJobLog
{
    [Key]
    [Column("job_log_id")]
    public long JobLogId { get; set; }

    [Column("job_name")]
    [MaxLength(64)]
    public string JobName { get; set; } = string.Empty;

    [Column("job_group")]
    [MaxLength(64)]
    public string JobGroup { get; set; } = string.Empty;

    [Column("invoke_target")]
    [MaxLength(500)]
    public string InvokeTarget { get; set; } = string.Empty;

    [Column("job_message")]
    [MaxLength(500)]
    public string? JobMessage { get; set; }

    [Column("status")]
    [MaxLength(1)]
    [DefaultOnInsert("0")]
    public string Status { get; set; } = string.Empty;

    [Column("exception_info")]
    [MaxLength(2000)]
    public string ExceptionInfo { get; set; } = string.Empty;

    [Column("start_time")]
    public DateTime? StartTime { get; set; }

    [Column("end_time")]
    public DateTime? EndTime { get; set; }

    [Column("create_time")]
    public DateTime? CreateTime { get; set; }
}

[Table("gen_table")]
public class GenTable : BaseEntity
{
    [Key]
    [Column("table_id")]
    public long TableId { get; set; }

    [Column("table_name")]
    [MaxLength(200)]
    public string TableName { get; set; } = string.Empty;

    [Column("table_comment")]
    [MaxLength(500)]
    public string TableComment { get; set; } = string.Empty;

    [Column("sub_table_name")]
    [MaxLength(64)]
    public string? SubTableName { get; set; }

    [Column("sub_table_fk_name")]
    [MaxLength(64)]
    public string? SubTableFkName { get; set; }

    [Column("class_name")]
    [MaxLength(100)]
    public string ClassName { get; set; } = string.Empty;

    [Column("tpl_category")]
    [MaxLength(200)]
    public string TplCategory { get; set; } = "crud";

    [Column("tpl_web_type")]
    [MaxLength(30)]
    public string TplWebType { get; set; } = "element-plus";

    [Column("package_name")]
    [MaxLength(100)]
    public string? PackageName { get; set; }

    [Column("module_name")]
    [MaxLength(30)]
    public string? ModuleName { get; set; }

    [Column("business_name")]
    [MaxLength(30)]
    public string? BusinessName { get; set; }

    [Column("function_name")]
    [MaxLength(50)]
    public string? FunctionName { get; set; }

    [Column("function_author")]
    [MaxLength(50)]
    public string? FunctionAuthor { get; set; }

    [Column("form_col_num")]
    public int FormColNum { get; set; } = 1;

    [Column("gen_type")]
    [MaxLength(1)]
    public string GenType { get; set; } = "0";

    [Column("gen_path")]
    [MaxLength(200)]
    public string GenPath { get; set; } = "/";

    [Column("options")]
    [MaxLength(1000)]
    public string? Options { get; set; }

    [NotMapped]
    public List<GenTableColumn> Columns { get; set; } = new();

    // 以下四個欄位對應 options（JSON）內的設定，供前端「產生資訊」表單讀寫
    [NotMapped] public string? TreeCode { get; set; }
    [NotMapped] public string? TreeName { get; set; }
    [NotMapped] public string? TreeParentCode { get; set; }
    [NotMapped] public string? ParentMenuId { get; set; }
}

[Table("gen_table_column")]
public class GenTableColumn : BaseEntity
{
    [Key]
    [Column("column_id")]
    public long ColumnId { get; set; }

    [Column("table_id")]
    public long TableId { get; set; }

    [Column("column_name")]
    [MaxLength(200)]
    public string? ColumnName { get; set; }

    [Column("column_comment")]
    [MaxLength(500)]
    public string? ColumnComment { get; set; }

    [Column("column_type")]
    [MaxLength(100)]
    public string? ColumnType { get; set; }

    [Column("java_type")]
    [MaxLength(500)]
    public string? JavaType { get; set; }

    [Column("java_field")]
    [MaxLength(200)]
    public string? JavaField { get; set; }

    [Column("is_pk")]
    [MaxLength(1)]
    public string? IsPk { get; set; }

    [Column("is_increment")]
    [MaxLength(1)]
    public string? IsIncrement { get; set; }

    [Column("is_required")]
    [MaxLength(1)]
    public string? IsRequired { get; set; }

    [Column("is_insert")]
    [MaxLength(1)]
    public string? IsInsert { get; set; }

    [Column("is_edit")]
    [MaxLength(1)]
    public string? IsEdit { get; set; }

    [Column("is_list")]
    [MaxLength(1)]
    public string? IsList { get; set; }

    [Column("is_query")]
    [MaxLength(1)]
    public string? IsQuery { get; set; }

    [Column("query_type")]
    [MaxLength(200)]
    public string QueryType { get; set; } = "EQ";

    [Column("html_type")]
    [MaxLength(200)]
    public string? HtmlType { get; set; }

    [Column("dict_type")]
    [MaxLength(200)]
    public string DictType { get; set; } = string.Empty;

    [Column("sort")]
    public int? Sort { get; set; }
}
