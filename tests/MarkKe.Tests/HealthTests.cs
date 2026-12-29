using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using MarkKe.Admin.Monitoring;
using MarkKe.Common.Abstractions;
using MarkKe.Framework.Cache;
using StackExchange.Redis;

namespace MarkKe.Tests;

/// <summary>/health 端點與啟動時的 Redis 檢查。</summary>
public class HealthTests : IClassFixture<ApiFactory>
{
    private readonly ApiFactory _factory;
    public HealthTests(ApiFactory factory) => _factory = factory;

    /// <summary>每個方法都會丟例外的快取，模擬 Redis 掛掉。</summary>
    private sealed class BrokenCache : ICacheService
    {
        private static Exception Boom() => new InvalidOperationException("連線失敗 password=SuperSecret host=10.1.2.3");
        public Task<T?> GetAsync<T>(string key, CancellationToken ct = default) => throw Boom();
        public Task SetAsync<T>(string key, T value, TimeSpan? expiry = null, CancellationToken ct = default) => throw Boom();
        public Task RemoveAsync(string key, CancellationToken ct = default) => throw Boom();
        public Task RemoveByPrefixAsync(string prefix, CancellationToken ct = default) => throw Boom();
        public Task<IReadOnlyList<string>> GetKeysAsync(string pattern = "*", CancellationToken ct = default) => throw Boom();
        public Task<bool> ExistsAsync(string key, CancellationToken ct = default) => throw Boom();
        public Task<CacheInfo> GetInfoAsync(CancellationToken ct = default) => throw Boom();
    }

    private static IConfiguration Config(params (string, string)[] kv)
        => new ConfigurationBuilder().AddInMemoryCollection(kv.Select(x => new KeyValuePair<string, string?>(x.Item1, x.Item2))).Build();

    // ------------------------------------------------------------------ /health
    [Fact]
    public async Task Health_is_anonymous_and_reports_database_and_cache()
    {
        var resp = await _factory.CreateClient().GetAsync("/health");   // 不帶 token
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);

        var j = await resp.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Healthy", j.GetProperty("status").GetString());
        var checks = j.GetProperty("checks").EnumerateArray().ToDictionary(c => c.GetProperty("name").GetString()!);
        Assert.Equal(["cache", "database"], checks.Keys.Order().ToArray());
        Assert.All(checks.Values, c => Assert.Equal("Healthy", c.GetProperty("status").GetString()));
        Assert.Contains("Memory", checks["cache"].GetProperty("description").GetString());
    }

    [Fact]
    public async Task Health_returns_503_without_leaking_exception_details_when_cache_is_down()
    {
        using var broken = _factory.WithWebHostBuilder(b => b.ConfigureServices(s =>
            s.Replace(ServiceDescriptor.Singleton<ICacheService, BrokenCache>())));

        var resp = await broken.CreateClient().GetAsync("/health");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, resp.StatusCode);

        var body = await resp.Content.ReadAsStringAsync();
        Assert.Contains("\"status\":\"Unhealthy\"", body);
        Assert.DoesNotContain("SuperSecret", body);
        Assert.DoesNotContain("10.1.2.3", body);

        var j = JsonDocument.Parse(body).RootElement;
        var byName = j.GetProperty("checks").EnumerateArray().ToDictionary(c => c.GetProperty("name").GetString()!);
        Assert.Equal("Unhealthy", byName["cache"].GetProperty("status").GetString());
        Assert.Equal("Healthy", byName["database"].GetProperty("status").GetString());   // 只標出壞掉的那一項
    }

    // ------------------------------------------------------------------ 降級（偏慢）
    [Fact]
    public async Task Slow_checks_are_degraded_but_still_return_200()
    {
        using var slow = _factory.WithWebHostBuilder(b => b.UseSetting("Health:DegradedThresholdMs", "0"));   // 門檻 0：任何耗時都算偏慢

        var resp = await slow.CreateClient().GetAsync("/health");
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);        // 降級仍可服務，不能讓負載平衡器把它摘掉

        var j = await resp.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Degraded", j.GetProperty("status").GetString());
        foreach (var c in j.GetProperty("checks").EnumerateArray())
        {
            Assert.Equal("Degraded", c.GetProperty("status").GetString());
            Assert.Contains("偏慢", c.GetProperty("description").GetString());
        }
    }

    [Fact]
    public async Task Failure_outranks_slowness()
    {
        using var f = _factory.WithWebHostBuilder(b =>
        {
            b.UseSetting("Health:DegradedThresholdMs", "0");
            b.ConfigureServices(s => s.Replace(ServiceDescriptor.Singleton<ICacheService, BrokenCache>()));
        });

        var resp = await f.CreateClient().GetAsync("/health");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, resp.StatusCode);
        var j = await resp.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Unhealthy", j.GetProperty("status").GetString());
        var cache = j.GetProperty("checks").EnumerateArray().Single(c => c.GetProperty("name").GetString() == "cache");
        Assert.Equal("Unhealthy", cache.GetProperty("status").GetString());     // 壞掉的標異常，不是降級
    }

    [Fact]
    public void Threshold_evaluation_and_config_parsing()
    {
        var limit = TimeSpan.FromMilliseconds(1000);
        Assert.Equal(HealthStatus.Healthy, HealthThreshold.Evaluate("x", TimeSpan.FromMilliseconds(999), limit, "ok").Status);
        Assert.Equal(HealthStatus.Healthy, HealthThreshold.Evaluate("x", limit, limit, "ok").Status);          // 剛好等於門檻不算慢
        var slow = HealthThreshold.Evaluate("資料庫", TimeSpan.FromMilliseconds(1500), limit, "ok");
        Assert.Equal(HealthStatus.Degraded, slow.Status);
        Assert.Contains("1500 ms", slow.Description);
        Assert.Contains("1000 ms", slow.Description);

        Assert.Equal(TimeSpan.FromMilliseconds(1000), HealthThreshold.Get(Config()));                                   // 未設定 → 預設
        Assert.Equal(TimeSpan.FromMilliseconds(250), HealthThreshold.Get(Config(("Health:DegradedThresholdMs", "250"))));
        Assert.Equal(TimeSpan.Zero, HealthThreshold.Get(Config(("Health:DegradedThresholdMs", "0"))));
        Assert.Equal(TimeSpan.FromMilliseconds(1000), HealthThreshold.Get(Config(("Health:DegradedThresholdMs", "-5"))));  // 負數 → 預設
    }

    // ------------------------------------------------------------------ 啟動檢查
    [Fact]
    public async Task Startup_check_is_skipped_for_memory_cache()
    {
        var sp = new ServiceCollection().AddSingleton<ICacheService, BrokenCache>().BuildServiceProvider();
        await CachePing.VerifyAtStartupAsync(sp, Config(("Cache:Provider", "Memory")));   // 不檢查，不應丟例外
        await CachePing.VerifyAtStartupAsync(sp, Config());                                // 未設定 = Memory
    }

    [Fact]
    public async Task Startup_check_fails_fast_with_actionable_message_and_no_password()
    {
        var sp = new ServiceCollection().AddSingleton<ICacheService, BrokenCache>().BuildServiceProvider();
        var cfg = Config(("Cache:Provider", "Redis"), ("Cache:RedisConnection", "redis.internal:6380,password=SuperSecret"));

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => CachePing.VerifyAtStartupAsync(sp, cfg));
        Assert.Contains("Cache:Provider", ex.Message);
        Assert.Contains("redis.internal:6380", ex.Message);
        Assert.Contains("Memory", ex.Message);                 // 告訴使用者可以改回記憶體快取
        Assert.DoesNotContain("SuperSecret", ex.Message);      // 訊息不含密碼
        Assert.NotNull(ex.InnerException);                      // 原始例外保留供除錯
    }

    [Fact]
    public async Task Startup_check_fails_against_a_really_unreachable_redis()
    {
        // 埠 1 沒有任何服務；用真正的 RedisCacheService 走完整條連線路徑
        var sp = new ServiceCollection()
            .AddSingleton<IConnectionMultiplexer>(_ => ConnectionMultiplexer.Connect("localhost:1,connectTimeout=1000,connectRetry=1"))
            .AddSingleton<ICacheService, RedisCacheService>()
            .BuildServiceProvider();
        var cfg = Config(("Cache:Provider", "Redis"), ("Cache:RedisConnection", "localhost:1"));

        var sw = global::System.Diagnostics.Stopwatch.StartNew();
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => CachePing.VerifyAtStartupAsync(sp, cfg));
        Assert.Contains("localhost:1", ex.Message);
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(10), $"檢查應在逾時內結束，實際 {sw.Elapsed}");
    }

    [Fact]
    public void DescribeEndpoints_hides_everything_but_host_and_port()
    {
        var s = CachePing.DescribeEndpoints("a.example:6379,b.example:6380,password=SuperSecret,ssl=true");
        Assert.Contains("a.example:6379", s);
        Assert.Contains("b.example:6380", s);
        Assert.DoesNotContain("SuperSecret", s);
        Assert.DoesNotContain("ssl", s);
    }

    [Fact]
    public async Task Ping_works_against_memory_cache()
    {
        var sp = new ServiceCollection().AddMemoryCache().AddSingleton<ICacheService, MemoryCacheService>().BuildServiceProvider();
        await CachePing.PingAsync(sp.GetRequiredService<ICacheService>());
    }
}

/// <summary>後台「健康狀態」頁：/monitor/health 端點與選單種子／升級。</summary>
public class HealthPageTests : IClassFixture<ApiFactory>
{
    private readonly ApiFactory _factory;
    public HealthPageTests(ApiFactory factory) => _factory = factory;

    [Fact]
    public async Task MonitorHealth_requires_login()
    {
        var j = await _factory.CreateClient().GetFromJsonAsync<JsonElement>("/monitor/health");
        Assert.Equal(401, j.GetProperty("code").GetInt32());
    }

    [Fact]
    public async Task MonitorHealth_returns_report_in_ajax_result()
    {
        var c = await _factory.CreateAdminClientAsync();
        var j = await c.GetFromJsonAsync<JsonElement>("/monitor/health");
        Assert.Equal(200, j.GetProperty("code").GetInt32());

        var d = j.GetProperty("data");
        Assert.Equal("Healthy", d.GetProperty("status").GetString());
        Assert.False(string.IsNullOrEmpty(d.GetProperty("checkedAt").GetString()));
        Assert.Equal(["cache", "database"], d.GetProperty("checks").EnumerateArray().Select(x => x.GetProperty("name").GetString()!).Order().ToArray());
    }

    [Fact]
    public async Task Fresh_database_has_health_menu_under_monitor_and_admin_gets_the_route()
    {
        var c = await _factory.CreateAdminClientAsync();
        var routers = await c.GetFromJsonAsync<JsonElement>("/getRouters");
        var monitor = routers.GetProperty("data").EnumerateArray().Single(r => r.GetProperty("path").GetString() == "/monitor");
        var health = monitor.GetProperty("children").EnumerateArray().Single(r => r.GetProperty("path").GetString() == "health");
        Assert.Equal("monitor/health/index", health.GetProperty("component").GetString());
    }

    // ------------------------------------------------------------------ 既有資料庫升級
    private static async Task<MarkKe.Data.MarkKeDbContext> NewDbAsync(string file)
    {
        var opts = new Microsoft.EntityFrameworkCore.DbContextOptionsBuilder<MarkKe.Data.MarkKeDbContext>()
            .UseSqlite($"Data Source={file}").Options;
        var db = new MarkKe.Data.MarkKeDbContext(opts);
        await MarkKe.Data.DatabaseSeeder.InitializeAsync(db);
        return db;
    }

    [Fact]
    public async Task Existing_database_without_the_menu_gets_it_added_once_and_disabled_state_is_respected()
    {
        var file = Path.Combine(Path.GetTempPath(), $"upgrade-{Guid.NewGuid():N}.db");
        try
        {
            await using var db = await NewDbAsync(file);
            // 模擬「舊版建立的資料庫」：沒有健康狀態選單
            await db.SysRoleMenus.Where(r => r.MenuId == 118).ExecuteDeleteAsync();
            await db.SysMenus.Where(m => m.MenuId == 118).ExecuteDeleteAsync();
            db.ChangeTracker.Clear();

            await MarkKe.Data.DatabaseSeeder.InitializeAsync(db);                 // 重新啟動
            Assert.True(await db.SysMenus.AnyAsync(m => m.MenuId == 118 && m.ParentId == 2 && m.Perms == "monitor:health:list"));
            Assert.True(await db.SysRoleMenus.AnyAsync(r => r.RoleId == 2 && r.MenuId == 118));   // 看得到伺服器監控的角色也看得到
            Assert.Equal(1, await db.SysMenus.CountAsync(m => m.MenuId == 118));
            Assert.Equal(1, await db.SysRoleMenus.CountAsync(r => r.RoleId == 2 && r.MenuId == 118));

            // 再啟動一次不會重複加入
            await MarkKe.Data.DatabaseSeeder.InitializeAsync(db);
            Assert.Equal(1, await db.SysMenus.CountAsync(m => m.MenuId == 118));
            Assert.Equal(1, await db.SysRoleMenus.CountAsync(r => r.RoleId == 2 && r.MenuId == 118));

            // 停用（而非刪除）的選單要被尊重：不改回啟用、不重複建立
            await db.SysMenus.Where(m => m.MenuId == 118).ExecuteUpdateAsync(s => s.SetProperty(m => m.Status, "1"));
            await MarkKe.Data.DatabaseSeeder.InitializeAsync(db);
            Assert.Equal("1", (await db.SysMenus.AsNoTracking().SingleAsync(m => m.MenuId == 118)).Status);
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            foreach (var f in Directory.GetFiles(Path.GetTempPath(), Path.GetFileName(file) + "*")) File.Delete(f);
        }
    }

    [Fact]
    public async Task Upgrade_does_not_touch_roles_that_cannot_see_server_monitor()
    {
        var file = Path.Combine(Path.GetTempPath(), $"upgrade-{Guid.NewGuid():N}.db");
        try
        {
            await using var db = await NewDbAsync(file);
            await db.SysRoleMenus.Where(r => r.MenuId == 118 || r.MenuId == 112).ExecuteDeleteAsync();
            await db.SysMenus.Where(m => m.MenuId == 118).ExecuteDeleteAsync();
            db.ChangeTracker.Clear();

            await MarkKe.Data.DatabaseSeeder.InitializeAsync(db);
            Assert.True(await db.SysMenus.AnyAsync(m => m.MenuId == 118));
            Assert.False(await db.SysRoleMenus.AnyAsync(r => r.MenuId == 118));   // 角色 2 沒有 112 → 不自動授權
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            foreach (var f in Directory.GetFiles(Path.GetTempPath(), Path.GetFileName(file) + "*")) File.Delete(f);
        }
    }
}
