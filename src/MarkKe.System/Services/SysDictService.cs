using Microsoft.EntityFrameworkCore;
using MarkKe.Common.Abstractions;
using MarkKe.Common.Constants;
using MarkKe.Common.Core.Page;
using MarkKe.Data;
using MarkKe.Data.Entities;

namespace MarkKe.System.Services;

public class SysDictService
{
    private readonly MarkKeDbContext _db;
    private readonly ICacheService _cache;

    public SysDictService(MarkKeDbContext db, ICacheService cache)
    {
        _db = db;
        _cache = cache;
    }

    public async Task<TableDataInfo> SelectDictTypePageAsync(SysDictType query, PageQuery page)
    {
        var q = _db.SysDictTypes.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(query.DictName)) q = q.Where(d => d.DictName.Contains(query.DictName));
        if (!string.IsNullOrWhiteSpace(query.DictType)) q = q.Where(d => d.DictType.Contains(query.DictType));
        if (!string.IsNullOrWhiteSpace(query.Status)) q = q.Where(d => d.Status == query.Status);

        var total = await q.CountAsync();
        var rows = await q.OrderBy(d => d.DictId)
            .Skip((Math.Max(1, page.PageNum) - 1) * Math.Max(1, page.PageSize))
            .Take(Math.Max(1, page.PageSize))
            .ToListAsync();
        return new TableDataInfo(rows, total);
    }

    public async Task<List<SysDictType>> SelectDictTypeAllAsync()
        => await _db.SysDictTypes.AsNoTracking().OrderBy(d => d.DictId).ToListAsync();

    public async Task<SysDictType?> SelectDictTypeByIdAsync(long dictId)
        => await _db.SysDictTypes.AsNoTracking().FirstOrDefaultAsync(d => d.DictId == dictId);

    public async Task<bool> CheckDictTypeUniqueAsync(SysDictType dict)
        => !await _db.SysDictTypes.AnyAsync(d => d.DictType == dict.DictType && d.DictId != dict.DictId);

    public async Task<int> InsertDictTypeAsync(SysDictType dict)
    {
        dict.CreateTime = DateTime.UtcNow;
        _db.SysDictTypes.Add(dict);
        var rows = await _db.SaveChangesAsync();
        await RefreshDictCacheAsync();
        return rows;
    }

    public async Task<int> UpdateDictTypeAsync(SysDictType dict)
    {
        var existing = await _db.SysDictTypes.FirstOrDefaultAsync(d => d.DictId == dict.DictId);
        if (existing is null) return 0;

        var oldType = existing.DictType;
        existing.DictName = dict.DictName;
        existing.DictType = dict.DictType;
        existing.Status = dict.Status;
        existing.Remark = dict.Remark;
        existing.UpdateBy = dict.UpdateBy;
        existing.UpdateTime = DateTime.UtcNow;

        if (oldType != dict.DictType)
        {
            var dataList = await _db.SysDictData.Where(x => x.DictType == oldType).ToListAsync();
            foreach (var item in dataList) item.DictType = dict.DictType;
        }
        var rows = await _db.SaveChangesAsync();
        await RefreshDictCacheAsync();
        return rows;
    }

    public async Task<int> DeleteDictTypeByIdsAsync(long[] dictIds)
    {
        var items = await _db.SysDictTypes.Where(d => dictIds.Contains(d.DictId)).ToListAsync();
        _db.SysDictTypes.RemoveRange(items);
        var rows = await _db.SaveChangesAsync();
        await RefreshDictCacheAsync();
        return rows;
    }

    public async Task<List<SysDictData>> SelectDictDataByTypeAsync(string dictType)
    {
        var cacheKey = MarkKeConstants.SysDictKey + dictType;
        var cached = await _cache.GetAsync<List<SysDictData>>(cacheKey);
        if (cached is { Count: > 0 }) return cached;

        var data = await _db.SysDictData.AsNoTracking()
            .Where(d => d.DictType == dictType && d.Status == MarkKeConstants.Normal)
            .OrderBy(d => d.DictSort)
            .ToListAsync();

        if (data.Count > 0)
            await _cache.SetAsync(cacheKey, data);

        return data;
    }

    public async Task<TableDataInfo> SelectDictDataPageAsync(SysDictData query, PageQuery page)
    {
        var q = _db.SysDictData.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(query.DictType)) q = q.Where(d => d.DictType == query.DictType);
        if (!string.IsNullOrWhiteSpace(query.DictLabel)) q = q.Where(d => d.DictLabel.Contains(query.DictLabel));
        if (!string.IsNullOrWhiteSpace(query.Status)) q = q.Where(d => d.Status == query.Status);

        var total = await q.CountAsync();
        var rows = await q.OrderBy(d => d.DictSort)
            .Skip((Math.Max(1, page.PageNum) - 1) * Math.Max(1, page.PageSize))
            .Take(Math.Max(1, page.PageSize))
            .ToListAsync();
        return new TableDataInfo(rows, total);
    }

    public async Task<SysDictData?> SelectDictDataByIdAsync(long dictCode)
        => await _db.SysDictData.AsNoTracking().FirstOrDefaultAsync(d => d.DictCode == dictCode);

    public async Task<int> InsertDictDataAsync(SysDictData data)
    {
        data.CreateTime = DateTime.UtcNow;
        _db.SysDictData.Add(data);
        var rows = await _db.SaveChangesAsync();
        await _cache.RemoveAsync(MarkKeConstants.SysDictKey + data.DictType);
        return rows;
    }

    public async Task<int> UpdateDictDataAsync(SysDictData data)
    {
        var existing = await _db.SysDictData.FirstOrDefaultAsync(d => d.DictCode == data.DictCode);
        if (existing is null) return 0;

        existing.DictSort = data.DictSort;
        existing.DictLabel = data.DictLabel;
        existing.DictValue = data.DictValue;
        existing.DictType = data.DictType;
        existing.CssClass = data.CssClass;
        existing.ListClass = data.ListClass;
        existing.IsDefault = data.IsDefault;
        existing.Status = data.Status;
        existing.Remark = data.Remark;
        existing.UpdateBy = data.UpdateBy;
        existing.UpdateTime = DateTime.UtcNow;

        var rows = await _db.SaveChangesAsync();
        await _cache.RemoveAsync(MarkKeConstants.SysDictKey + existing.DictType);
        return rows;
    }

    public async Task<int> DeleteDictDataByIdsAsync(long[] dictCodes)
    {
        var items = await _db.SysDictData.Where(d => dictCodes.Contains(d.DictCode)).ToListAsync();
        _db.SysDictData.RemoveRange(items);
        var rows = await _db.SaveChangesAsync();
        await RefreshDictCacheAsync();
        return rows;
    }

    public async Task RefreshDictCacheAsync()
    {
        await _cache.RemoveByPrefixAsync(MarkKeConstants.SysDictKey);
        var all = await _db.SysDictData.AsNoTracking().Where(d => d.Status == MarkKeConstants.Normal).OrderBy(d => d.DictSort).ToListAsync();
        foreach (var group in all.GroupBy(d => d.DictType))
        {
            await _cache.SetAsync(MarkKeConstants.SysDictKey + group.Key, group.ToList());
        }
    }
}
