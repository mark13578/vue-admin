using System.Collections.Concurrent;
using System.Text.Json;
using Microsoft.Extensions.Caching.Memory;
using MarkKe.Common.Abstractions;
using StackExchange.Redis;

namespace MarkKe.Framework.Cache;

public class MemoryCacheService : ICacheService
{
    private readonly IMemoryCache _cache;
    private readonly ConcurrentDictionary<string, byte> _keys = new();

    public MemoryCacheService(IMemoryCache cache) => _cache = cache;

    public Task<T?> GetAsync<T>(string key, CancellationToken ct = default)
        => Task.FromResult(_cache.TryGetValue(key, out T? value) ? value : default);

    public Task SetAsync<T>(string key, T value, TimeSpan? expiry = null, CancellationToken ct = default)
    {
        var opts = new MemoryCacheEntryOptions();
        if (expiry.HasValue)
            opts.AbsoluteExpirationRelativeToNow = expiry.Value;

        opts.RegisterPostEvictionCallback((evictedKey, _, _, _) =>
        {
            if (evictedKey is string k) _keys.TryRemove(k, out _);
        });

        _cache.Set(key, value, opts);
        _keys[key] = 0;
        return Task.CompletedTask;
    }

    public Task RemoveAsync(string key, CancellationToken ct = default)
    {
        _cache.Remove(key);
        _keys.TryRemove(key, out _);
        return Task.CompletedTask;
    }

    public Task RemoveByPrefixAsync(string prefix, CancellationToken ct = default)
    {
        foreach (var key in _keys.Keys.Where(k => k.StartsWith(prefix, StringComparison.Ordinal)))
        {
            _cache.Remove(key);
            _keys.TryRemove(key, out _);
        }
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<string>> GetKeysAsync(string pattern = "*", CancellationToken ct = default)
    {
        var prefix = pattern.TrimEnd('*');
        IReadOnlyList<string> result = string.IsNullOrEmpty(prefix)
            ? _keys.Keys.ToList()
            : _keys.Keys.Where(k => k.StartsWith(prefix, StringComparison.Ordinal)).ToList();
        return Task.FromResult(result);
    }

    public Task<bool> ExistsAsync(string key, CancellationToken ct = default)
        => Task.FromResult(_cache.TryGetValue(key, out _));

    public Task<CacheInfo> GetInfoAsync(CancellationToken ct = default)
    {
        var proc = global::System.Diagnostics.Process.GetCurrentProcess();
        var info = new Dictionary<string, string>
        {
            ["redis_version"] = "記憶體快取（程序內）",
            ["redis_mode"] = "standalone",
            ["tcp_port"] = "-",
            ["connected_clients"] = "1",
            ["uptime_in_days"] = ((int)(DateTime.Now - proc.StartTime).TotalDays).ToString(),
            ["used_memory_human"] = $"{GC.GetTotalMemory(false) / 1024.0 / 1024.0:F2}M",
            ["used_cpu_user_children"] = "0",
            ["maxmemory_human"] = "不限制",
            ["aof_enabled"] = "0",
            ["rdb_last_bgsave_status"] = "-",
            ["instantaneous_input_kbps"] = "0",
            ["instantaneous_output_kbps"] = "0"
        };
        return Task.FromResult(new CacheInfo(info, _keys.Count, []));
    }
}

public class RedisCacheService : ICacheService
{
    private readonly IConnectionMultiplexer _redis;
    private readonly IDatabase _db;
    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web);

    public RedisCacheService(IConnectionMultiplexer redis)
    {
        _redis = redis;
        _db = redis.GetDatabase();
    }

    public async Task<T?> GetAsync<T>(string key, CancellationToken ct = default)
    {
        var val = await _db.StringGetAsync(key);
        if (val.IsNullOrEmpty) return default;
        if (typeof(T) == typeof(string)) return (T)(object)val.ToString();
        return JsonSerializer.Deserialize<T>(val.ToString(), JsonOpts);
    }

    public async Task SetAsync<T>(string key, T value, TimeSpan? expiry = null, CancellationToken ct = default)
    {
        string raw = value is string s ? s : JsonSerializer.Serialize(value, JsonOpts);
        if (expiry.HasValue)
            await _db.StringSetAsync(key, raw, expiry.Value);
        else
            await _db.StringSetAsync(key, raw);
    }

    public async Task RemoveAsync(string key, CancellationToken ct = default)
        => await _db.KeyDeleteAsync(key);

    public async Task RemoveByPrefixAsync(string prefix, CancellationToken ct = default)
    {
        var keys = await GetKeysAsync($"{prefix}*", ct);
        if (keys.Count > 0)
        {
            await _db.KeyDeleteAsync(keys.Select(k => (RedisKey)k).ToArray());
        }
    }

    public Task<IReadOnlyList<string>> GetKeysAsync(string pattern = "*", CancellationToken ct = default)
    {
        var endpoints = _redis.GetEndPoints();
        var server = _redis.GetServer(endpoints[0]);
        IReadOnlyList<string> keys = server.Keys(pattern: pattern).Select(k => k.ToString()).ToList();
        return Task.FromResult(keys);
    }

    public async Task<bool> ExistsAsync(string key, CancellationToken ct = default)
        => await _db.KeyExistsAsync(key);

    public async Task<CacheInfo> GetInfoAsync(CancellationToken ct = default)
    {
        var server = _redis.GetServer(_redis.GetEndPoints()[0]);
        var groups = await server.InfoAsync();
        var (info, stats) = FlattenInfo(groups.SelectMany(g => g.Select(kv => (g.Key, kv.Key, kv.Value))));
        var dbSize = await server.DatabaseSizeAsync();
        return new CacheInfo(info, dbSize, stats);
    }

    /// <summary>把 INFO 的各區段攤平成「欄位 → 值」，並把 cmdstat_xxx 轉成各指令的呼叫次數（供前端圓餅圖）。</summary>
    public static (Dictionary<string, string> Info, List<CacheCommandStat> Stats) FlattenInfo(IEnumerable<(string Section, string Key, string Value)> items)
    {
        var info = new Dictionary<string, string>();
        var stats = new List<CacheCommandStat>();
        foreach (var (section, key, value) in items)
        {
            if (section.Equals("Commandstats", StringComparison.OrdinalIgnoreCase) && key.StartsWith("cmdstat_", StringComparison.Ordinal))
            {
                // 例：cmdstat_get -> calls=12,usec=34,usec_per_call=2.83
                var calls = value.Split(',').Select(x => x.Split('=')).FirstOrDefault(x => x.Length == 2 && x[0] == "calls");
                if (calls is not null && long.TryParse(calls[1], out var n))
                    stats.Add(new CacheCommandStat(key["cmdstat_".Length..], n));
            }
            else
            {
                info[key] = value;
            }
        }
        return (info, stats);
    }
}
