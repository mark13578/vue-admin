using Microsoft.EntityFrameworkCore;
using MarkKe.Common.Abstractions;
using MarkKe.Common.Constants;
using MarkKe.Common.Core.Page;
using MarkKe.Data;
using MarkKe.Data.Entities;

namespace MarkKe.System.Services;

public class SysConfigService
{
    private readonly MarkKeDbContext _db;
    private readonly ICacheService _cache;

    public SysConfigService(MarkKeDbContext db, ICacheService cache)
    {
        _db = db;
        _cache = cache;
    }

    public async Task<TableDataInfo> SelectConfigPageAsync(SysConfig query, PageQuery page)
    {
        var q = _db.SysConfigs.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(query.ConfigName)) q = q.Where(c => c.ConfigName.Contains(query.ConfigName));
        if (!string.IsNullOrWhiteSpace(query.ConfigKey)) q = q.Where(c => c.ConfigKey.Contains(query.ConfigKey));
        if (!string.IsNullOrWhiteSpace(query.ConfigType)) q = q.Where(c => c.ConfigType == query.ConfigType);

        var total = await q.CountAsync();
        var rows = await q.OrderBy(c => c.ConfigId)
            .Skip((Math.Max(1, page.PageNum) - 1) * Math.Max(1, page.PageSize))
            .Take(Math.Max(1, page.PageSize))
            .ToListAsync();
        return new TableDataInfo(rows, total);
    }

    public async Task<SysConfig?> SelectConfigByIdAsync(int configId)
        => await _db.SysConfigs.AsNoTracking().FirstOrDefaultAsync(c => c.ConfigId == configId);

    public async Task<string> SelectConfigByKeyAsync(string configKey)
    {
        var cacheKey = MarkKeConstants.SysConfigKey + configKey;
        var cached = await _cache.GetAsync<string>(cacheKey);
        if (cached is not null) return cached;

        var cfg = await _db.SysConfigs.AsNoTracking().FirstOrDefaultAsync(c => c.ConfigKey == configKey);
        if (cfg is null) return string.Empty;
        await _cache.SetAsync(cacheKey, cfg.ConfigValue);
        return cfg.ConfigValue;
    }

    public async Task<bool> CheckConfigKeyUniqueAsync(SysConfig config)
        => !await _db.SysConfigs.AnyAsync(c => c.ConfigKey == config.ConfigKey && c.ConfigId != config.ConfigId);

    public async Task<int> InsertConfigAsync(SysConfig config)
    {
        config.CreateTime = DateTime.UtcNow;
        _db.SysConfigs.Add(config);
        var rows = await _db.SaveChangesAsync();
        await _cache.SetAsync(MarkKeConstants.SysConfigKey + config.ConfigKey, config.ConfigValue);
        return rows;
    }

    public async Task<int> UpdateConfigAsync(SysConfig config)
    {
        var existing = await _db.SysConfigs.FirstOrDefaultAsync(c => c.ConfigId == config.ConfigId);
        if (existing is null) return 0;

        existing.ConfigName = config.ConfigName;
        existing.ConfigKey = config.ConfigKey;
        existing.ConfigValue = config.ConfigValue;
        existing.ConfigType = config.ConfigType;
        existing.Remark = config.Remark;
        existing.UpdateBy = config.UpdateBy;
        existing.UpdateTime = DateTime.UtcNow;

        var rows = await _db.SaveChangesAsync();
        await _cache.SetAsync(MarkKeConstants.SysConfigKey + existing.ConfigKey, existing.ConfigValue);
        return rows;
    }

    public async Task<int> DeleteConfigByIdsAsync(int[] configIds)
    {
        var items = await _db.SysConfigs.Where(c => configIds.Contains(c.ConfigId)).ToListAsync();
        _db.SysConfigs.RemoveRange(items);
        var rows = await _db.SaveChangesAsync();
        await _cache.RemoveByPrefixAsync(MarkKeConstants.SysConfigKey);
        return rows;
    }

    public async Task RefreshConfigCacheAsync()
    {
        await _cache.RemoveByPrefixAsync(MarkKeConstants.SysConfigKey);
        var all = await _db.SysConfigs.AsNoTracking().ToListAsync();
        foreach (var cfg in all)
            await _cache.SetAsync(MarkKeConstants.SysConfigKey + cfg.ConfigKey, cfg.ConfigValue);
    }
}
