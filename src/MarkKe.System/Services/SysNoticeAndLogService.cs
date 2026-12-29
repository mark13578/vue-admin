using Microsoft.EntityFrameworkCore;
using MarkKe.Common.Abstractions;
using MarkKe.Common.Constants;
using MarkKe.Common.Core.Page;
using MarkKe.Data;
using MarkKe.Data.Entities;
using MarkKe.Framework.Security;

namespace MarkKe.System.Services;

public class SysNoticeService
{
    private readonly MarkKeDbContext _db;

    public SysNoticeService(MarkKeDbContext db) => _db = db;

    public async Task<TableDataInfo> SelectNoticePageAsync(SysNotice query, PageQuery page)
    {
        var q = _db.SysNotices.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(query.NoticeTitle)) q = q.Where(n => n.NoticeTitle.Contains(query.NoticeTitle));
        if (!string.IsNullOrWhiteSpace(query.NoticeType)) q = q.Where(n => n.NoticeType == query.NoticeType);
        if (!string.IsNullOrWhiteSpace(query.CreateBy)) q = q.Where(n => n.CreateBy != null && n.CreateBy.Contains(query.CreateBy));

        var total = await q.CountAsync();
        var rows = await q.OrderByDescending(n => n.NoticeId)
            .Skip((Math.Max(1, page.PageNum) - 1) * Math.Max(1, page.PageSize))
            .Take(Math.Max(1, page.PageSize))
            .ToListAsync();
        return new TableDataInfo(rows, total);
    }

    public async Task<SysNotice?> SelectNoticeByIdAsync(int noticeId)
        => await _db.SysNotices.AsNoTracking().FirstOrDefaultAsync(n => n.NoticeId == noticeId);

    public async Task<int> InsertNoticeAsync(SysNotice notice)
    {
        notice.CreateTime = DateTime.UtcNow;
        _db.SysNotices.Add(notice);
        return await _db.SaveChangesAsync();
    }

    public async Task<int> UpdateNoticeAsync(SysNotice notice)
    {
        var existing = await _db.SysNotices.FirstOrDefaultAsync(n => n.NoticeId == notice.NoticeId);
        if (existing is null) return 0;
        existing.NoticeTitle = notice.NoticeTitle;
        existing.NoticeType = notice.NoticeType;
        existing.NoticeContent = notice.NoticeContent;
        existing.Status = notice.Status;
        existing.UpdateBy = notice.UpdateBy;
        existing.UpdateTime = DateTime.UtcNow;
        return await _db.SaveChangesAsync();
    }

    /// <summary>首頁頂部通知（最新 10 筆已發布公告，含目前使用者已讀狀態與未讀總數）。</summary>
    public async Task<(List<object> Items, int Unread)> SelectTopNoticesAsync(long userId)
    {
        var published = _db.SysNotices.AsNoTracking().Where(n => n.Status == MarkKeConstants.Normal);
        var readIds = _db.SysNoticeReads.Where(r => r.UserId == userId).Select(r => r.NoticeId);
        var unread = await published.CountAsync(n => !readIds.Contains(n.NoticeId));
        var top = await published.OrderByDescending(n => n.NoticeId).Take(10).ToListAsync();
        var topIds = top.Select(n => n.NoticeId).ToList();
        var read = (await _db.SysNoticeReads.Where(r => r.UserId == userId && topIds.Contains(r.NoticeId))
            .Select(r => r.NoticeId).ToListAsync()).ToHashSet();
        var items = top.Select(n => (object)new
        {
            n.NoticeId, n.NoticeTitle, n.NoticeType, n.NoticeContent, n.Status, n.CreateBy, n.CreateTime,
            IsRead = read.Contains(n.NoticeId)
        }).ToList();
        return (items, unread);
    }

    public async Task MarkReadAsync(long userId, params int[] noticeIds)
    {
        var existing = (await _db.SysNoticeReads.Where(r => r.UserId == userId && noticeIds.Contains(r.NoticeId))
            .Select(r => r.NoticeId).ToListAsync()).ToHashSet();
        var valid = await _db.SysNotices.Where(n => noticeIds.Contains(n.NoticeId)).Select(n => n.NoticeId).ToListAsync();
        foreach (var id in valid.Where(id => !existing.Contains(id)))
            _db.SysNoticeReads.Add(new SysNoticeRead { NoticeId = id, UserId = userId, ReadTime = DateTime.UtcNow });
        await _db.SaveChangesAsync();
    }

    public async Task<TableDataInfo> SelectReadUsersAsync(int noticeId, string? searchValue, PageQuery page)
    {
        var q = from r in _db.SysNoticeReads.AsNoTracking()
                join u in _db.SysUsers.AsNoTracking() on r.UserId equals u.UserId
                join d in _db.SysDepts.AsNoTracking() on u.DeptId equals d.DeptId into dj
                from d in dj.DefaultIfEmpty()
                where r.NoticeId == noticeId
                select new { u.UserName, u.NickName, DeptName = d != null ? d.DeptName : null, u.Phonenumber, r.ReadTime };
        if (!string.IsNullOrWhiteSpace(searchValue))
            q = q.Where(x => x.UserName.Contains(searchValue) || x.NickName.Contains(searchValue)
                          || (x.Phonenumber != null && x.Phonenumber.Contains(searchValue)));
        var total = await q.CountAsync();
        var rows = await q.OrderByDescending(x => x.ReadTime)
            .Skip((Math.Max(1, page.PageNum) - 1) * Math.Max(1, page.PageSize))
            .Take(Math.Max(1, page.PageSize)).ToListAsync();
        return new TableDataInfo(rows.Cast<object>(), total);
    }

    public async Task<int> DeleteNoticeByIdsAsync(int[] noticeIds)
    {
        var items = await _db.SysNotices.Where(n => noticeIds.Contains(n.NoticeId)).ToListAsync();
        _db.SysNotices.RemoveRange(items);
        return await _db.SaveChangesAsync();
    }
}

public class SysLogService
{
    private readonly MarkKeDbContext _db;

    public SysLogService(MarkKeDbContext db) => _db = db;

    public async Task<TableDataInfo> SelectOperLogPageAsync(SysOperLog query, PageQuery page)
    {
        var q = _db.SysOperLogs.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(query.Title)) q = q.Where(x => x.Title.Contains(query.Title));
        if (!string.IsNullOrWhiteSpace(query.OperName)) q = q.Where(x => x.OperName.Contains(query.OperName));
        if (!string.IsNullOrWhiteSpace(query.OperIp)) q = q.Where(x => x.OperIp.Contains(query.OperIp));

        var total = await q.CountAsync();
        var rows = await q.OrderByDescending(x => x.OperId)
            .Skip((Math.Max(1, page.PageNum) - 1) * Math.Max(1, page.PageSize))
            .Take(Math.Max(1, page.PageSize))
            .ToListAsync();
        return new TableDataInfo(rows, total);
    }

    public async Task<int> DeleteOperLogByIdsAsync(long[] operIds)
    {
        var items = await _db.SysOperLogs.Where(x => operIds.Contains(x.OperId)).ToListAsync();
        _db.SysOperLogs.RemoveRange(items);
        return await _db.SaveChangesAsync();
    }

    public async Task<int> CleanOperLogAsync()
        => await _db.SysOperLogs.ExecuteDeleteAsync();

    public async Task<TableDataInfo> SelectLogininforPageAsync(SysLogininfor query, PageQuery page)
    {
        var q = _db.SysLogininfors.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(query.UserName)) q = q.Where(x => x.UserName.Contains(query.UserName));
        if (!string.IsNullOrWhiteSpace(query.Ipaddr)) q = q.Where(x => x.Ipaddr.Contains(query.Ipaddr));
        if (!string.IsNullOrWhiteSpace(query.Status)) q = q.Where(x => x.Status == query.Status);

        var total = await q.CountAsync();
        var rows = await q.OrderByDescending(x => x.InfoId)
            .Skip((Math.Max(1, page.PageNum) - 1) * Math.Max(1, page.PageSize))
            .Take(Math.Max(1, page.PageSize))
            .ToListAsync();
        return new TableDataInfo(rows, total);
    }

    public async Task<int> DeleteLogininforByIdsAsync(long[] infoIds)
    {
        var items = await _db.SysLogininfors.Where(x => infoIds.Contains(x.InfoId)).ToListAsync();
        _db.SysLogininfors.RemoveRange(items);
        return await _db.SaveChangesAsync();
    }

    public async Task<int> CleanLogininforAsync()
        => await _db.SysLogininfors.ExecuteDeleteAsync();
}

public class SysOnlineService
{
    private readonly ICacheService _cache;
    private readonly ITenantContext _tenant;

    public SysOnlineService(ICacheService cache, ITenantContext tenant)
    {
        _cache = cache;
        _tenant = tenant;
    }

    public async Task<List<object>> GetOnlineUsersAsync(string? ipaddr, string? userName)
    {
        var keys = await _cache.GetKeysAsync($"{MarkKeConstants.LoginTokenKey}*");
        var list = new List<object>();
        foreach (var k in keys)
        {
            var user = await _cache.GetAsync<LoginUser>(k);
            if (user is null || user.TenantId != _tenant.TenantId) continue;   // 只看得到自己租戶的線上使用者
            if (!string.IsNullOrWhiteSpace(ipaddr) && !user.Ipaddr.Contains(ipaddr)) continue;
            if (!string.IsNullOrWhiteSpace(userName) && !user.User.UserName.Contains(userName)) continue;

            list.Add(new
            {
                tokenId = user.Token,
                deptName = user.User.Dept?.DeptName ?? "",
                userName = user.User.UserName,
                ipaddr = user.Ipaddr,
                loginLocation = user.LoginLocation,
                browser = user.Browser,
                os = user.Os,
                loginTime = user.LoginTime
            });
        }
        return list;
    }

    public async Task ForceLogoutAsync(string tokenId)
    {
        var key = MarkKeConstants.LoginTokenKey + tokenId;
        var user = await _cache.GetAsync<LoginUser>(key);
        if (user is null || user.TenantId != _tenant.TenantId) return;   // 不可強制登出其他租戶的人
        await _cache.RemoveAsync(key);
    }
}
