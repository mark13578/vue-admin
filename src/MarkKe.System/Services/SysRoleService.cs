using Microsoft.EntityFrameworkCore;
using MarkKe.Common.Constants;
using MarkKe.Common.Core.Page;
using MarkKe.Common.Exceptions;
using MarkKe.Data;
using MarkKe.Data.Entities;

namespace MarkKe.System.Services;

public class SysRoleService
{
    private readonly MarkKeDbContext _db;

    public SysRoleService(MarkKeDbContext db) => _db = db;

    public async Task<TableDataInfo> SelectRolePageAsync(SysRole query, PageQuery page)
    {
        var q = _db.SysRoles.AsNoTracking().Where(r => r.DelFlag == MarkKeConstants.DelFlagExist);
        if (query.RoleId > 0) q = q.Where(r => r.RoleId == query.RoleId);
        if (!string.IsNullOrWhiteSpace(query.RoleName)) q = q.Where(r => r.RoleName.Contains(query.RoleName));
        if (!string.IsNullOrWhiteSpace(query.RoleKey)) q = q.Where(r => r.RoleKey.Contains(query.RoleKey));
        if (!string.IsNullOrWhiteSpace(query.Status)) q = q.Where(r => r.Status == query.Status);

        var total = await q.CountAsync();
        var rows = await q.OrderBy(r => r.RoleSort)
            .Skip((Math.Max(1, page.PageNum) - 1) * Math.Max(1, page.PageSize))
            .Take(Math.Max(1, page.PageSize))
            .ToListAsync();

        return new TableDataInfo(rows, total);
    }

    public async Task<List<SysRole>> SelectRoleAllAsync()
        => await _db.SysRoles.AsNoTracking().Where(r => r.DelFlag == MarkKeConstants.DelFlagExist).OrderBy(r => r.RoleSort).ToListAsync();

    public async Task<List<SysRole>> SelectRolesByUserIdAsync(long userId)
    {
        var all = await SelectRoleAllAsync();
        var userRoleIds = await _db.SysUserRoles.Where(ur => ur.UserId == userId).Select(ur => ur.RoleId).ToHashSetAsync();
        foreach (var r in all)
        {
            if (userRoleIds.Contains(r.RoleId)) r.Flag = true;
        }
        return all;
    }

    public async Task<SysRole?> SelectRoleByIdAsync(long roleId)
        => await _db.SysRoles.AsNoTracking().FirstOrDefaultAsync(r => r.RoleId == roleId && r.DelFlag == MarkKeConstants.DelFlagExist);

    public async Task<bool> CheckRoleNameUniqueAsync(SysRole role)
        => !await _db.SysRoles.AnyAsync(r => r.RoleName == role.RoleName && r.RoleId != role.RoleId && r.DelFlag == MarkKeConstants.DelFlagExist);

    public async Task<bool> CheckRoleKeyUniqueAsync(SysRole role)
        => !await _db.SysRoles.AnyAsync(r => r.RoleKey == role.RoleKey && r.RoleId != role.RoleId && r.DelFlag == MarkKeConstants.DelFlagExist);

    public async Task<int> InsertRoleAsync(SysRole role)
    {
        role.DelFlag = MarkKeConstants.DelFlagExist;
        role.CreateTime = DateTime.UtcNow;
        _db.SysRoles.Add(role);
        var rows = await _db.SaveChangesAsync();

        if (role.MenuIds is { Length: > 0 })
        {
            _db.SysRoleMenus.AddRange(role.MenuIds.Select(mid => new SysRoleMenu { RoleId = role.RoleId, MenuId = mid }));
            await _db.SaveChangesAsync();
        }
        return rows;
    }

    public async Task<int> UpdateRoleAsync(SysRole role)
    {
        if (role.RoleId == 1L) throw new ServiceException("不允許操作超級管理員角色");
        var existing = await _db.SysRoles.FirstOrDefaultAsync(r => r.RoleId == role.RoleId);
        if (existing is null) return 0;

        existing.RoleName = role.RoleName;
        existing.RoleKey = role.RoleKey;
        existing.RoleSort = role.RoleSort;
        existing.Status = role.Status;
        existing.MenuCheckStrictly = role.MenuCheckStrictly;
        existing.DeptCheckStrictly = role.DeptCheckStrictly;
        existing.Remark = role.Remark;
        existing.UpdateBy = role.UpdateBy;
        existing.UpdateTime = DateTime.UtcNow;

        var oldMenus = await _db.SysRoleMenus.Where(rm => rm.RoleId == role.RoleId).ToListAsync();
        _db.SysRoleMenus.RemoveRange(oldMenus);
        if (role.MenuIds is { Length: > 0 })
        {
            _db.SysRoleMenus.AddRange(role.MenuIds.Select(mid => new SysRoleMenu { RoleId = role.RoleId, MenuId = mid }));
        }
        return await _db.SaveChangesAsync();
    }

    public async Task<int> AuthDataScopeAsync(SysRole role)
    {
        if (role.RoleId == 1L) throw new ServiceException("不允許操作超級管理員角色");
        var existing = await _db.SysRoles.FirstOrDefaultAsync(r => r.RoleId == role.RoleId);
        if (existing is null) return 0;

        existing.DataScope = role.DataScope;
        existing.DeptCheckStrictly = role.DeptCheckStrictly;
        existing.UpdateBy = role.UpdateBy;
        existing.UpdateTime = DateTime.UtcNow;

        var oldDepts = await _db.SysRoleDepts.Where(rd => rd.RoleId == role.RoleId).ToListAsync();
        _db.SysRoleDepts.RemoveRange(oldDepts);
        if (role.DeptIds is { Length: > 0 })
        {
            _db.SysRoleDepts.AddRange(role.DeptIds.Select(did => new SysRoleDept { RoleId = role.RoleId, DeptId = did }));
        }
        return await _db.SaveChangesAsync();
    }

    public async Task<int> UpdateRoleStatusAsync(long roleId, string status, string? updateBy)
    {
        if (roleId == 1L) throw new ServiceException("不允許停用超級管理員角色");
        var existing = await _db.SysRoles.FirstOrDefaultAsync(r => r.RoleId == roleId);
        if (existing is null) return 0;
        existing.Status = status;
        existing.UpdateBy = updateBy;
        existing.UpdateTime = DateTime.UtcNow;
        return await _db.SaveChangesAsync();
    }

    public async Task<int> DeleteRoleByIdsAsync(long[] roleIds)
    {
        if (roleIds.Contains(1L)) throw new ServiceException("不允許刪除超級管理員角色");
        var roles = await _db.SysRoles.Where(r => roleIds.Contains(r.RoleId)).ToListAsync();
        foreach (var r in roles)
        {
            if (await _db.SysUserRoles.AnyAsync(ur => ur.RoleId == r.RoleId))
                throw new ServiceException($"{r.RoleName}已指派給使用者，無法刪除");
            r.DelFlag = MarkKeConstants.DelFlagDeleted;
            r.UpdateTime = DateTime.UtcNow;
        }
        return await _db.SaveChangesAsync();
    }

    public async Task<TableDataInfo> SelectAllocatedListAsync(long roleId, string? userName, string? phonenumber, PageQuery page)
    {
        var q = from u in _db.SysUsers.AsNoTracking()
                join ur in _db.SysUserRoles on u.UserId equals ur.UserId
                where ur.RoleId == roleId && u.DelFlag == MarkKeConstants.DelFlagExist
                select u;

        if (!string.IsNullOrWhiteSpace(userName)) q = q.Where(u => u.UserName.Contains(userName));
        if (!string.IsNullOrWhiteSpace(phonenumber)) q = q.Where(u => u.Phonenumber != null && u.Phonenumber.Contains(phonenumber));

        var total = await q.CountAsync();
        var rows = await q.OrderBy(u => u.UserId)
            .Skip((Math.Max(1, page.PageNum) - 1) * Math.Max(1, page.PageSize))
            .Take(Math.Max(1, page.PageSize))
            .ToListAsync();
        foreach (var u in rows) u.Password = null;
        return new TableDataInfo(rows, total);
    }

    public async Task<TableDataInfo> SelectUnallocatedListAsync(long roleId, string? userName, string? phonenumber, PageQuery page)
    {
        var allocatedIds = _db.SysUserRoles.Where(ur => ur.RoleId == roleId).Select(ur => ur.UserId);
        var q = _db.SysUsers.AsNoTracking()
            .Where(u => u.DelFlag == MarkKeConstants.DelFlagExist && !allocatedIds.Contains(u.UserId));

        if (!string.IsNullOrWhiteSpace(userName)) q = q.Where(u => u.UserName.Contains(userName));
        if (!string.IsNullOrWhiteSpace(phonenumber)) q = q.Where(u => u.Phonenumber != null && u.Phonenumber.Contains(phonenumber));

        var total = await q.CountAsync();
        var rows = await q.OrderBy(u => u.UserId)
            .Skip((Math.Max(1, page.PageNum) - 1) * Math.Max(1, page.PageSize))
            .Take(Math.Max(1, page.PageSize))
            .ToListAsync();
        foreach (var u in rows) u.Password = null;
        return new TableDataInfo(rows, total);
    }

    public async Task<int> DeleteAuthUserAsync(long roleId, long userId)
    {
        var items = await _db.SysUserRoles.Where(ur => ur.RoleId == roleId && ur.UserId == userId).ToListAsync();
        _db.SysUserRoles.RemoveRange(items);
        return await _db.SaveChangesAsync();
    }

    public async Task<int> DeleteAuthUsersAsync(long roleId, long[] userIds)
    {
        var items = await _db.SysUserRoles.Where(ur => ur.RoleId == roleId && userIds.Contains(ur.UserId)).ToListAsync();
        _db.SysUserRoles.RemoveRange(items);
        return await _db.SaveChangesAsync();
    }

    public async Task<int> InsertAuthUsersAsync(long roleId, long[] userIds)
    {
        var existing = await _db.SysUserRoles.Where(ur => ur.RoleId == roleId && userIds.Contains(ur.UserId)).Select(ur => ur.UserId).ToHashSetAsync();
        var toAdd = userIds.Where(uid => !existing.Contains(uid)).Select(uid => new SysUserRole { RoleId = roleId, UserId = uid });
        _db.SysUserRoles.AddRange(toAdd);
        return await _db.SaveChangesAsync();
    }
}
