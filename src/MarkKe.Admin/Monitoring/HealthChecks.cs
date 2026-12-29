using System.Diagnostics;
using System.Text.Json;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using MarkKe.Common.Abstractions;
using MarkKe.Data;
using StackExchange.Redis;

namespace MarkKe.Admin.Monitoring;

/// <summary>回應時間超過門檻視為「降級」（仍可用但偏慢）。門檻由 Health:DegradedThresholdMs 設定，預設 1000 毫秒。</summary>
public static class HealthThreshold
{
    public const int DefaultMs = 1000;

    public static TimeSpan Get(IConfiguration config)
    {
        var ms = config.GetValue<int?>("Health:DegradedThresholdMs");
        return TimeSpan.FromMilliseconds(ms is >= 0 ? ms.Value : DefaultMs);   // 未設定、負數都用預設
    }

    /// <summary>花的時間超過門檻 → 降級，否則正常。（失敗由呼叫端另外判為異常，優先於降級。）</summary>
    public static HealthCheckResult Evaluate(string what, TimeSpan elapsed, TimeSpan threshold, string okMessage)
        => elapsed > threshold
            ? HealthCheckResult.Degraded($"{what}回應偏慢（{(long)elapsed.TotalMilliseconds} ms，門檻 {(long)threshold.TotalMilliseconds} ms）")
            : HealthCheckResult.Healthy(okMessage);
}

/// <summary>資料庫可連線且能執行查詢。</summary>
public class DatabaseHealthCheck(MarkKeDbContext db, IConfiguration config, ILogger<DatabaseHealthCheck> logger) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken ct = default)
    {
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(5));
            var sw = Stopwatch.StartNew();
            await db.Database.ExecuteSqlRawAsync("SELECT 1", timeout.Token);
            return HealthThreshold.Evaluate("資料庫", sw.Elapsed, HealthThreshold.Get(config), "資料庫正常");
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "健康檢查：資料庫無法使用");
            // 對外只給概括訊息，避免洩漏連線字串或主機資訊；細節在記錄檔
            return HealthCheckResult.Unhealthy("資料庫無法使用");
        }
    }
}

/// <summary>快取可寫入、讀回、刪除（Redis 時等同確認連線與權限）。</summary>
public class CacheHealthCheck(ICacheService cache, IConfiguration config, ILogger<CacheHealthCheck> logger) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken ct = default)
    {
        var provider = CachePing.ProviderName(config);
        try
        {
            var sw = Stopwatch.StartNew();
            await CachePing.PingAsync(cache, ct);
            return HealthThreshold.Evaluate($"快取（{provider}）", sw.Elapsed, HealthThreshold.Get(config), $"快取正常（{provider}）");
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "健康檢查：快取無法使用（{Provider}）", provider);
            return HealthCheckResult.Unhealthy($"快取無法使用（{provider}）");
        }
    }
}

public static class CachePing
{
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(3);

    public static string ProviderName(IConfiguration config)
        => string.Equals(config["Cache:Provider"]?.Trim(), "redis", StringComparison.OrdinalIgnoreCase) ? "Redis" : "Memory";

    /// <summary>寫入 → 讀回 → 刪除一個短效期的測試 key；任何一步失敗或逾時就丟例外。</summary>
    public static async Task PingAsync(ICacheService cache, CancellationToken ct = default)
    {
        var key = $"health:ping:{Guid.NewGuid():N}";
        await Task.Run(async () =>
        {
            await cache.SetAsync(key, "ok", TimeSpan.FromSeconds(10), ct);
            var v = await cache.GetAsync<string>(key, ct);
            await cache.RemoveAsync(key, ct);
            if (v != "ok") throw new InvalidOperationException("快取寫入後讀不回來");
        }, ct).WaitAsync(Timeout, ct);   // StackExchange.Redis 的非同步呼叫不吃 CancellationToken，用 WaitAsync 兜底逾時
    }

    /// <summary>
    /// 啟動時檢查：設為 Redis 卻連不上就直接讓程式啟動失敗，並給出可操作的訊息，
    /// 而不是等到第一個請求才在深處丟出難懂的例外。記憶體快取不需檢查。
    /// </summary>
    public static async Task VerifyAtStartupAsync(IServiceProvider services, IConfiguration config)
    {
        if (ProviderName(config) != "Redis") return;

        try
        {
            await PingAsync(services.GetRequiredService<ICacheService>());
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException(
                $"Cache:Provider 設為 Redis，但無法使用 Redis（{DescribeEndpoints(config["Cache:RedisConnection"])}）。" +
                "請確認 Redis 已啟動、位址／密碼正確（Cache:RedisConnection），或將 Cache:Provider 改為 Memory。", ex);
        }
    }

    /// <summary>只取主機與埠給人看，不含密碼等其他設定。</summary>
    public static string DescribeEndpoints(string? connection)
    {
        try
        {
            var eps = ConfigurationOptions.Parse(connection ?? "localhost:6379").EndPoints;
            return string.Join(", ", eps.Select(Describe));
        }
        catch { return "連線字串格式不正確"; }
    }

    private static string Describe(global::System.Net.EndPoint e) => e switch
    {
        global::System.Net.DnsEndPoint d => $"{d.Host}:{d.Port}",
        _ => e.ToString() ?? ""
    };
}

public static class HealthEndpoint
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = false };

    /// <summary>對外只輸出狀態、各項名稱與概括描述、耗時；不含例外細節。</summary>
    public static object ToDto(HealthReport report) => new
    {
        status = report.Status.ToString(),
        totalDurationMs = (long)report.TotalDuration.TotalMilliseconds,
        checkedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
        checks = report.Entries.Select(e => new
        {
            name = e.Key,
            status = e.Value.Status.ToString(),
            description = e.Value.Description,
            durationMs = (long)e.Value.Duration.TotalMilliseconds
        }).ToList()
    };

    public static async Task Write(HttpContext ctx, HealthReport report)
    {
        ctx.Response.ContentType = "application/json; charset=utf-8";
        await ctx.Response.WriteAsync(JsonSerializer.Serialize(ToDto(report), Json));
    }

    public static HealthCheckOptions Options() => new() { ResponseWriter = Write };
}
