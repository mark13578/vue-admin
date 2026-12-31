using Microsoft.EntityFrameworkCore;
using MarkKe.Common.Constants;
using MarkKe.Common.Exceptions;
using MarkKe.Data;
using MarkKe.Data.Entities;

namespace MarkKe.System.Services;

public class SysDeptService
{
    private readonly MarkKeDbContext _db;

    public SysDeptService(MarkKeDbContext db) => _db = db;

    /// <summary>批次更新排序：ids 與 orderNums 依位置一一對應。</summary>
    public async Task<int> UpdateSortAsync(long[] ids, int[] orderNums)
    {
        if (ids.Length != orderNums.Length) throw new ServiceException("排序參數數量不一致");
        var map = ids.Zip(orderNums).ToDictionary(x => x.First, x => x.Second);
        var items = await _db.SysDepts.Where(x => ids.Contains(x.DeptId)).ToListAsync();
        foreach (var it in items) { it.OrderNum = map[it.DeptId]; it.UpdateTime = DateTime.UtcNow; }
        return await _db.SaveChangesAsync();
    }

    public async Task<List<SysDept>> SelectDeptListAsync(SysDept query)
    {
        var q = _db.SysDepts.AsNoTracking().Where(d => d.DelFlag == MarkKeConstants.DelFlagExist);
        if (query.DeptId > 0) q = q.Where(d => d.DeptId == query.DeptId);
        if (query.ParentId > 0) q = q.Where(d => d.ParentId == query.ParentId);
        if (!string.IsNullOrWhiteSpace(query.DeptName)) q = q.Where(d => d.DeptName.Contains(query.DeptName));
        if (!string.IsNullOrWhiteSpace(query.Status)) q = q.Where(d => d.Status == query.Status);

        return await q.OrderBy(d => d.ParentId).ThenBy(d => d.OrderNum).ToListAsync();
    }

    public async Task<List<TreeSelectVo>> SelectDeptTreeListAsync(SysDept query)
    {
        var depts = await SelectDeptListAsync(query);
        var tree = BuildDeptTree(depts);
        return tree.Select(ToTreeSelect).ToList();
    }

    private static TreeSelectVo ToTreeSelect(SysDept dept) => new()
    {
        Id = dept.DeptId,
        Label = dept.DeptName,
        Disabled = dept.Status == MarkKeConstants.Disable,
        Children = dept.Children.Count > 0 ? dept.Children.Select(ToTreeSelect).ToList() : null
    };

    public static List<SysDept> BuildDeptTree(List<SysDept> depts)
    {
        var ids = depts.Select(d => d.DeptId).ToHashSet();
        var roots = depts.Where(d => !ids.Contains(d.ParentId)).ToList();
        if (roots.Count == 0) roots = depts.Where(d => d.ParentId == 0).ToList();
        foreach (var root in roots)
        {
            FillChildren(depts, root);
        }
        return roots;
    }

    private static void FillChildren(List<SysDept> all, SysDept parent)
    {
        parent.Children = all.Where(d => d.ParentId == parent.DeptId).ToList();
        foreach (var child in parent.Children)
            FillChildren(all, child);
    }

    public async Task<List<long>> SelectDeptListByRoleIdAsync(long roleId)
    {
        var role = await _db.SysRoles.AsNoTracking().FirstOrDefaultAsync(r => r.RoleId == roleId);
        var deptIds = await _db.SysRoleDepts.Where(rd => rd.RoleId == roleId).Select(rd => rd.DeptId).ToListAsync();
        if (role is not null && role.DeptCheckStrictly && deptIds.Count > 0)
        {
            var parentIds = await _db.SysDepts.Where(d => deptIds.Contains(d.DeptId)).Select(d => d.ParentId).Distinct().ToListAsync();
            deptIds = deptIds.Where(id => !parentIds.Contains(id)).ToList();
        }
        return deptIds;
    }

    public async Task<SysDept?> SelectDeptByIdAsync(long deptId)
        => await _db.SysDepts.AsNoTracking().FirstOrDefaultAsync(d => d.DeptId == deptId);

    public async Task<bool> CheckDeptNameUniqueAsync(SysDept dept)
        => !await _db.SysDepts.AnyAsync(d => d.DeptName == dept.DeptName && d.ParentId == dept.ParentId && d.DeptId != dept.DeptId && d.DelFlag == MarkKeConstants.DelFlagExist);

    public async Task<bool> HasChildByDeptIdAsync(long deptId)
        => await _db.SysDepts.AnyAsync(d => d.ParentId == deptId && d.DelFlag == MarkKeConstants.DelFlagExist);

    public async Task<bool> CheckDeptExistUserAsync(long deptId)
        => await _db.SysUsers.AnyAsync(u => u.DeptId == deptId && u.DelFlag == MarkKeConstants.DelFlagExist);

    /// <summary>指定了主管時：確認該使用者存在，並把顯示用的負責人文字同步成他的暱稱。</summary>
    private async Task ApplyLeaderAsync(SysDept dept)
    {
        if (dept.LeaderUserId is not { } uid) return;
        var user = await _db.SysUsers.AsNoTracking().FirstOrDefaultAsync(u => u.UserId == uid && u.DelFlag == MarkKeConstants.DelFlagExist)
                   ?? throw new ServiceException("所選的部門主管不存在");
        dept.Leader = user.NickName.Length > 20 ? user.NickName[..20] : user.NickName;
    }

    public async Task<int> InsertDeptAsync(SysDept dept)
    {
        await ApplyLeaderAsync(dept);
        var parent = await _db.SysDepts.AsNoTracking().FirstOrDefaultAsync(d => d.DeptId == dept.ParentId);
        if (parent is not null && parent.Status != MarkKeConstants.Normal)
            throw new ServiceException("部門停用，不允許新增");

        dept.Ancestors = parent is not null ? $"{parent.Ancestors},{dept.ParentId}" : "0";
        dept.DelFlag = MarkKeConstants.DelFlagExist;
        dept.CreateTime = DateTime.UtcNow;
        _db.SysDepts.Add(dept);
        return await _db.SaveChangesAsync();
    }

    public async Task<int> UpdateDeptAsync(SysDept dept)
    {
        var existing = await _db.SysDepts.FirstOrDefaultAsync(d => d.DeptId == dept.DeptId);
        if (existing is null) return 0;
        await ApplyLeaderAsync(dept);

        var newParent = await _db.SysDepts.AsNoTracking().FirstOrDefaultAsync(d => d.DeptId == dept.ParentId);
        existing.ParentId = dept.ParentId;
        existing.Ancestors = newParent is not null ? $"{newParent.Ancestors},{dept.ParentId}" : "0";
        existing.DeptName = dept.DeptName;
        existing.OrderNum = dept.OrderNum;
        existing.Leader = dept.Leader;
        existing.LeaderUserId = dept.LeaderUserId;
        existing.Phone = dept.Phone;
        existing.Email = dept.Email;
        existing.Status = dept.Status;
        existing.UpdateBy = dept.UpdateBy;
        existing.UpdateTime = DateTime.UtcNow;
        return await _db.SaveChangesAsync();
    }

    public async Task<int> DeleteDeptByIdAsync(long deptId)
    {
        var existing = await _db.SysDepts.FirstOrDefaultAsync(d => d.DeptId == deptId);
        if (existing is null) return 0;
        existing.DelFlag = MarkKeConstants.DelFlagDeleted;
        return await _db.SaveChangesAsync();
    }
}
