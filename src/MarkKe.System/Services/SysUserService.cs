using Microsoft.EntityFrameworkCore;
using MarkKe.Common.Constants;
using MarkKe.Common.Core.Page;
using MarkKe.Common.Exceptions;
using MarkKe.Common.Utils;
using MarkKe.Data;
using MarkKe.Data.Entities;

namespace MarkKe.System.Services;

public class SysUserService
{
    private readonly MarkKeDbContext _db;

    public SysUserService(MarkKeDbContext db) => _db = db;

    public async Task<TableDataInfo> SelectUserPageAsync(SysUser query, PageQuery page)
    {
        var q = _db.SysUsers.AsNoTracking().Where(u => u.DelFlag == MarkKeConstants.DelFlagExist);

        if (query.UserId > 0) q = q.Where(u => u.UserId == query.UserId);
        if (!string.IsNullOrWhiteSpace(query.UserName)) q = q.Where(u => u.UserName.Contains(query.UserName));
        if (!string.IsNullOrWhiteSpace(query.Status)) q = q.Where(u => u.Status == query.Status);
        if (!string.IsNullOrWhiteSpace(query.Phonenumber)) q = q.Where(u => u.Phonenumber != null && u.Phonenumber.Contains(query.Phonenumber));

        if (query.DeptId.HasValue && query.DeptId.Value > 0)
        {
            var deptId = query.DeptId.Value;
            var deptIdStr = deptId.ToString();
            var childDeptIds = await _db.SysDepts.AsNoTracking()
                .Where(d => d.DeptId == deptId || d.Ancestors.Contains("," + deptIdStr))
                .Select(d => d.DeptId)
                .ToListAsync();
            q = q.Where(u => u.DeptId.HasValue && childDeptIds.Contains(u.DeptId.Value));
        }

        var total = await q.CountAsync();
        var users = await q.OrderBy(u => u.UserId)
            .Skip((Math.Max(1, page.PageNum) - 1) * Math.Max(1, page.PageSize))
            .Take(Math.Max(1, page.PageSize))
            .ToListAsync();

        var deptIds = users.Where(u => u.DeptId.HasValue).Select(u => u.DeptId!.Value).Distinct().ToList();
        var depts = await _db.SysDepts.AsNoTracking().Where(d => deptIds.Contains(d.DeptId)).ToDictionaryAsync(d => d.DeptId);
        foreach (var u in users)
        {
            u.Password = null;
            if (u.DeptId.HasValue && depts.TryGetValue(u.DeptId.Value, out var d))
                u.Dept = d;
        }

        return new TableDataInfo(users, total);
    }

    public async Task<SysUser?> SelectUserByIdAsync(long userId)
    {
        var user = await _db.SysUsers.AsNoTracking().FirstOrDefaultAsync(u => u.UserId == userId && u.DelFlag == MarkKeConstants.DelFlagExist);
        if (user is null) return null;
        user.Password = null;
        if (user.DeptId.HasValue)
            user.Dept = await _db.SysDepts.AsNoTracking().FirstOrDefaultAsync(d => d.DeptId == user.DeptId.Value);

        user.Roles = await (from r in _db.SysRoles.AsNoTracking()
                            join ur in _db.SysUserRoles on r.RoleId equals ur.RoleId
                            where ur.UserId == userId && r.DelFlag == MarkKeConstants.DelFlagExist
                            select r).ToListAsync();
        user.RoleIds = user.Roles.Select(r => r.RoleId).ToArray();
        user.PostIds = await _db.SysUserPosts.Where(up => up.UserId == userId).Select(up => up.PostId).ToArrayAsync();
        return user;
    }

    public async Task<SysUser?> SelectUserByUserNameAsync(string userName)
        => await _db.SysUsers.AsNoTracking().FirstOrDefaultAsync(u => u.UserName == userName && u.DelFlag == MarkKeConstants.DelFlagExist);

    public async Task<bool> CheckUserNameUniqueAsync(SysUser user)
        => !await _db.SysUsers.AnyAsync(u => u.UserName == user.UserName && u.UserId != user.UserId && u.DelFlag == MarkKeConstants.DelFlagExist);

    public async Task<bool> CheckPhoneUniqueAsync(SysUser user)
    {
        if (string.IsNullOrWhiteSpace(user.Phonenumber)) return true;
        return !await _db.SysUsers.AnyAsync(u => u.Phonenumber == user.Phonenumber && u.UserId != user.UserId && u.DelFlag == MarkKeConstants.DelFlagExist);
    }

    public async Task<bool> CheckEmailUniqueAsync(SysUser user)
    {
        if (string.IsNullOrWhiteSpace(user.Email)) return true;
        return !await _db.SysUsers.AnyAsync(u => u.Email == user.Email && u.UserId != user.UserId && u.DelFlag == MarkKeConstants.DelFlagExist);
    }

    public async Task<int> InsertUserAsync(SysUser user)
    {
        user.Password = SecurityUtils.HashPassword(string.IsNullOrWhiteSpace(user.Password) ? "123456" : user.Password);
        user.DelFlag = MarkKeConstants.DelFlagExist;
        user.CreateTime = DateTime.UtcNow;
        user.PwdUpdateDate = DateTime.UtcNow;
        _db.SysUsers.Add(user);
        var rows = await _db.SaveChangesAsync();

        await SyncUserRelationsAsync(user.UserId, user.RoleIds, user.PostIds);
        return rows;
    }

    public async Task<int> UpdateUserAsync(SysUser user)
    {
        var existing = await _db.SysUsers.FirstOrDefaultAsync(u => u.UserId == user.UserId);
        if (existing is null) return 0;

        existing.DeptId = user.DeptId;
        existing.NickName = user.NickName;
        existing.Email = user.Email;
        existing.Phonenumber = user.Phonenumber;
        existing.Sex = user.Sex;
        existing.Status = user.Status;
        existing.Remark = user.Remark;
        existing.UpdateBy = user.UpdateBy;
        existing.UpdateTime = DateTime.UtcNow;

        var rows = await _db.SaveChangesAsync();
        await SyncUserRelationsAsync(user.UserId, user.RoleIds, user.PostIds);
        return rows;
    }

    public async Task<int> UpdateUserStatusAsync(long userId, string status, string? updateBy)
    {
        var existing = await _db.SysUsers.FirstOrDefaultAsync(u => u.UserId == userId);
        if (existing is null) return 0;
        existing.Status = status;
        existing.UpdateBy = updateBy;
        existing.UpdateTime = DateTime.UtcNow;
        return await _db.SaveChangesAsync();
    }

    public async Task<int> ResetPwdAsync(long userId, string newPassword, string? updateBy)
    {
        var existing = await _db.SysUsers.FirstOrDefaultAsync(u => u.UserId == userId);
        if (existing is null) return 0;
        existing.Password = SecurityUtils.HashPassword(newPassword);
        existing.PwdUpdateDate = DateTime.UtcNow;
        existing.UpdateBy = updateBy;
        existing.UpdateTime = DateTime.UtcNow;
        return await _db.SaveChangesAsync();
    }

    public async Task<int> UpdateUserProfileAsync(SysUser user)
    {
        var existing = await _db.SysUsers.FirstOrDefaultAsync(u => u.UserId == user.UserId);
        if (existing is null) return 0;
        existing.NickName = user.NickName;
        existing.Phonenumber = user.Phonenumber;
        existing.Email = user.Email;
        existing.Sex = user.Sex;
        existing.UpdateTime = DateTime.UtcNow;
        return await _db.SaveChangesAsync();
    }

    public async Task<int> UpdateUserAvatarAsync(long userId, string avatar)
    {
        var existing = await _db.SysUsers.FirstOrDefaultAsync(u => u.UserId == userId);
        if (existing is null) return 0;
        existing.Avatar = avatar;
        existing.UpdateTime = DateTime.UtcNow;
        return await _db.SaveChangesAsync();
    }

    public async Task<int> DeleteUserByIdsAsync(long[] userIds)
    {
        if (userIds.Any(id => SecurityUtils.IsAdmin(id)))
            throw new ServiceException("不允許刪除超級管理員");

        var users = await _db.SysUsers.Where(u => userIds.Contains(u.UserId)).ToListAsync();
        foreach (var u in users)
        {
            u.DelFlag = MarkKeConstants.DelFlagDeleted;
            u.UpdateTime = DateTime.UtcNow;
        }
        return await _db.SaveChangesAsync();
    }

    public async Task InsertUserAuthAsync(long userId, long[]? roleIds)
    {
        var oldRoles = await _db.SysUserRoles.Where(ur => ur.UserId == userId).ToListAsync();
        _db.SysUserRoles.RemoveRange(oldRoles);
        if (roleIds is { Length: > 0 })
        {
            _db.SysUserRoles.AddRange(roleIds.Select(rid => new SysUserRole { UserId = userId, RoleId = rid }));
        }
        await _db.SaveChangesAsync();
    }

    private async Task SyncUserRelationsAsync(long userId, long[]? roleIds, long[]? postIds)
    {
        var oldRoles = await _db.SysUserRoles.Where(ur => ur.UserId == userId).ToListAsync();
        _db.SysUserRoles.RemoveRange(oldRoles);
        if (roleIds is { Length: > 0 })
            _db.SysUserRoles.AddRange(roleIds.Select(rid => new SysUserRole { UserId = userId, RoleId = rid }));

        var oldPosts = await _db.SysUserPosts.Where(up => up.UserId == userId).ToListAsync();
        _db.SysUserPosts.RemoveRange(oldPosts);
        if (postIds is { Length: > 0 })
            _db.SysUserPosts.AddRange(postIds.Select(pid => new SysUserPost { UserId = userId, PostId = pid }));

        await _db.SaveChangesAsync();
    }
}
