using Microsoft.EntityFrameworkCore;
using MarkKe.Common.Abstractions;
using MarkKe.Common.Constants;
using MarkKe.Common.Utils;
using MarkKe.Data;
using MarkKe.Data.Entities;

namespace MarkKe.Framework.Security;

public class PermissionService
{
    private readonly MarkKeDbContext _db;

    public PermissionService(MarkKeDbContext db) => _db = db;

    public async Task<HashSet<string>> GetRolePermissionAsync(SysUser user)
    {
        var roles = new HashSet<string>();
        if (SecurityUtils.IsAdmin(user.UserId))
        {
            roles.Add("admin");
            return roles;
        }

        var roleKeys = await (from r in _db.SysRoles
                              join ur in _db.SysUserRoles on r.RoleId equals ur.RoleId
                              where ur.UserId == user.UserId && r.DelFlag == MarkKeConstants.DelFlagExist && r.Status == MarkKeConstants.Normal
                              select r.RoleKey).ToListAsync();
        foreach (var k in roleKeys)
        {
            if (!string.IsNullOrWhiteSpace(k)) roles.Add(k.Trim());
        }
        return roles;
    }

    public async Task<HashSet<string>> GetMenuPermissionAsync(SysUser user)
    {
        var perms = new HashSet<string>();
        if (SecurityUtils.IsAdmin(user.UserId))
        {
            perms.Add(MarkKeConstants.AllPermission);
            return perms;
        }

        var list = await (from m in _db.SysMenus
                          join rm in _db.SysRoleMenus on m.MenuId equals rm.MenuId
                          join ur in _db.SysUserRoles on rm.RoleId equals ur.RoleId
                          join r in _db.SysRoles on ur.RoleId equals r.RoleId
                          where ur.UserId == user.UserId
                                && m.Status == MarkKeConstants.Normal
                                && r.Status == MarkKeConstants.Normal
                                && r.DelFlag == MarkKeConstants.DelFlagExist
                                && m.Perms != null && m.Perms != ""
                          select m.Perms!).Distinct().ToListAsync();

        // 其他租戶拿不到平台層級的權限（即使角色被加上了這些選單）
        if (TenantMenuPolicy.IsRestricted(_db.CurrentTenantId))
            list = list.Where(x => !TenantMenuPolicy.IsPlatformOnlyPerm(x)).ToList();

        foreach (var item in list)
        {
            foreach (var p in item.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                perms.Add(p);
            }
        }
        return perms;
    }

    public static bool HasPermission(LoginUser? loginUser, string permission)
    {
        if (loginUser is null || loginUser.Permissions.Count == 0) return false;
        if (loginUser.Permissions.Contains(MarkKeConstants.AllPermission)) return true;
        return loginUser.Permissions.Contains(permission.Trim());
    }
}
