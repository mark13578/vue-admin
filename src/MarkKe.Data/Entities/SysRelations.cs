using System.ComponentModel.DataAnnotations.Schema;

namespace MarkKe.Data.Entities;

[Table("sys_user_role")]
public class SysUserRole
{
    [Column("user_id")]
    public long UserId { get; set; }

    [Column("role_id")]
    public long RoleId { get; set; }
}

[Table("sys_role_menu")]
public class SysRoleMenu
{
    [Column("role_id")]
    public long RoleId { get; set; }

    [Column("menu_id")]
    public long MenuId { get; set; }
}

[Table("sys_role_dept")]
public class SysRoleDept
{
    [Column("role_id")]
    public long RoleId { get; set; }

    [Column("dept_id")]
    public long DeptId { get; set; }
}

[Table("sys_user_post")]
public class SysUserPost
{
    [Column("user_id")]
    public long UserId { get; set; }

    [Column("post_id")]
    public long PostId { get; set; }
}
