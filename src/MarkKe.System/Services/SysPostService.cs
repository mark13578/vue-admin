using Microsoft.EntityFrameworkCore;
using MarkKe.Common.Core.Page;
using MarkKe.Data;
using MarkKe.Data.Entities;

namespace MarkKe.System.Services;

public class SysPostService
{
    private readonly MarkKeDbContext _db;

    public SysPostService(MarkKeDbContext db) => _db = db;

    public async Task<TableDataInfo> SelectPostPageAsync(SysPost query, PageQuery page)
    {
        var q = _db.SysPosts.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(query.PostCode)) q = q.Where(p => p.PostCode.Contains(query.PostCode));
        if (!string.IsNullOrWhiteSpace(query.PostName)) q = q.Where(p => p.PostName.Contains(query.PostName));
        if (!string.IsNullOrWhiteSpace(query.Status)) q = q.Where(p => p.Status == query.Status);

        var total = await q.CountAsync();
        var rows = await q.OrderBy(p => p.PostSort)
            .Skip((Math.Max(1, page.PageNum) - 1) * Math.Max(1, page.PageSize))
            .Take(Math.Max(1, page.PageSize))
            .ToListAsync();
        return new TableDataInfo(rows, total);
    }

    public async Task<List<SysPost>> SelectPostAllAsync()
        => await _db.SysPosts.AsNoTracking().OrderBy(p => p.PostSort).ToListAsync();

    public async Task<SysPost?> SelectPostByIdAsync(long postId)
        => await _db.SysPosts.AsNoTracking().FirstOrDefaultAsync(p => p.PostId == postId);

    public async Task<bool> CheckPostNameUniqueAsync(SysPost post)
        => !await _db.SysPosts.AnyAsync(p => p.PostName == post.PostName && p.PostId != post.PostId);

    public async Task<bool> CheckPostCodeUniqueAsync(SysPost post)
        => !await _db.SysPosts.AnyAsync(p => p.PostCode == post.PostCode && p.PostId != post.PostId);

    public async Task<int> InsertPostAsync(SysPost post)
    {
        post.CreateTime = DateTime.UtcNow;
        _db.SysPosts.Add(post);
        return await _db.SaveChangesAsync();
    }

    public async Task<int> UpdatePostAsync(SysPost post)
    {
        var existing = await _db.SysPosts.FirstOrDefaultAsync(p => p.PostId == post.PostId);
        if (existing is null) return 0;
        existing.PostCode = post.PostCode;
        existing.PostName = post.PostName;
        existing.PostSort = post.PostSort;
        existing.Status = post.Status;
        existing.Remark = post.Remark;
        existing.UpdateBy = post.UpdateBy;
        existing.UpdateTime = DateTime.UtcNow;
        return await _db.SaveChangesAsync();
    }

    public async Task<int> DeletePostByIdsAsync(long[] postIds)
    {
        var items = await _db.SysPosts.Where(p => postIds.Contains(p.PostId)).ToListAsync();
        _db.SysPosts.RemoveRange(items);
        return await _db.SaveChangesAsync();
    }
}
