using System.Net.Http.Json;
using System.Text.Json;
using MarkKe.Admin.Monitoring;
using MarkKe.Framework.Cache;

namespace MarkKe.Tests;

/// <summary>伺服器監控（系統層 + .NET 程序層）與快取監控。</summary>
public class MonitorTests : IClassFixture<ApiFactory>
{
    private readonly ApiFactory _factory;
    public MonitorTests(ApiFactory factory) => _factory = factory;

    private async Task<JsonElement> GetDataAsync(string url)
    {
        var c = await _factory.CreateAdminClientAsync();
        var j = await c.GetFromJsonAsync<JsonElement>(url);
        Assert.Equal(200, j.GetProperty("code").GetInt32());
        return j.GetProperty("data");
    }

    // ------------------------------------------------------------------ /monitor/server
    [Fact]
    public async Task Server_reports_dotnet_runtime_not_jvm()
    {
        var d = await GetDataAsync("/monitor/server");

        Assert.False(d.TryGetProperty("jvm", out _));
        var rt = d.GetProperty("runtime");
        Assert.Equal(".NET", rt.GetProperty("name").GetString());
        Assert.Equal(Environment.Version.ToString(), rt.GetProperty("version").GetString());
        Assert.Equal(Environment.ProcessId, rt.GetProperty("processId").GetInt32());
        Assert.True(rt.GetProperty("threadCount").GetInt32() > 0);
        Assert.True(rt.GetProperty("gcHeapMb").GetDouble() > 0);

        var mem = rt.GetProperty("mem");
        Assert.True(mem.GetProperty("used").GetDouble() > 0);
        Assert.InRange(mem.GetProperty("usage").GetDouble(), 0, 100);
        Assert.InRange(rt.GetProperty("cpuUsage").GetDouble(), 0, 100);
    }

    [Fact]
    public async Task Server_system_metrics_are_real_values()
    {
        var d = await GetDataAsync("/monitor/server");

        Assert.True(d.GetProperty("cpu").GetProperty("cpuNum").GetInt32() >= 1);
        Assert.False(string.IsNullOrWhiteSpace(d.GetProperty("sys").GetProperty("computerIp").GetString()));
        Assert.NotEmpty(d.GetProperty("sysFiles").EnumerateArray());

        // Windows / Linux 會有數值；其他平台為 null（前端顯示「不支援」）
        var cpu = d.GetProperty("cpu");
        if (cpu.GetProperty("supported").GetBoolean())
        {
            var sum = cpu.GetProperty("used").GetDouble() + cpu.GetProperty("sys").GetDouble()
                    + cpu.GetProperty("wait").GetDouble() + cpu.GetProperty("free").GetDouble();
            Assert.InRange(sum, 99.0, 101.0);
        }
        var mem = d.GetProperty("mem");
        if (mem.GetProperty("supported").GetBoolean())
        {
            var total = mem.GetProperty("total").GetDouble();
            Assert.True(total > 0);
            Assert.True(mem.GetProperty("used").GetDouble() <= total);
            Assert.InRange(mem.GetProperty("usage").GetDouble(), 0, 100);
        }
    }

    [Fact]
    public void ProcStat_parses_cpu_line()
    {
        var s = SystemMetrics.ParseProcStat("cpu  100 20 30 400 50 6 7 8 0 0");
        Assert.Equal(new CpuSample(User: 120, Sys: 43, Idle: 400, Wait: 50), s);
        Assert.Null(SystemMetrics.ParseProcStat("cpu0 1 2 3 4 5"));
        Assert.Null(SystemMetrics.ParseProcStat("garbage"));
    }

    [Fact]
    public void Cpu_diff_computes_percentages_and_handles_no_change()
    {
        var a = new CpuSample(100, 100, 800, 0);
        var b = new CpuSample(150, 150, 900, 0);      // 差值：user 50、sys 50、idle 100
        var u = SystemMetrics.Diff(a, b)!.Value;
        Assert.Equal(25.0, u.User);
        Assert.Equal(25.0, u.Sys);
        Assert.Equal(50.0, u.Free);
        Assert.Null(SystemMetrics.Diff(a, a));        // 兩次取樣完全相同 → 無法計算
        Assert.Null(SystemMetrics.Diff(null, b));
    }

    [Fact]
    public void MemInfo_prefers_MemAvailable_and_falls_back_to_MemFree()
    {
        var withAvail = SystemMetrics.ParseMemInfo(["MemTotal:  1000 kB", "MemFree: 100 kB", "MemAvailable: 400 kB"])!.Value;
        Assert.Equal(1000UL * 1024, withAvail.Total);
        Assert.Equal(600UL * 1024, withAvail.Used);

        var old = SystemMetrics.ParseMemInfo(["MemTotal: 1000 kB", "MemFree: 100 kB"])!.Value;
        Assert.Equal(900UL * 1024, old.Used);

        Assert.Null(SystemMetrics.ParseMemInfo(["Foo: 1 kB"]));
    }

    // ------------------------------------------------------------------ /monitor/cache
    [Fact]
    public async Task Cache_monitor_returns_fields_the_page_needs_even_with_memory_cache()
    {
        var d = await GetDataAsync("/monitor/cache");

        var info = d.GetProperty("info");
        foreach (var f in new[] { "redis_version", "redis_mode", "tcp_port", "connected_clients", "uptime_in_days",
                     "used_memory_human", "used_cpu_user_children", "maxmemory_human", "aof_enabled",
                     "rdb_last_bgsave_status", "instantaneous_input_kbps", "instantaneous_output_kbps" })
            Assert.True(info.TryGetProperty(f, out _), $"缺少欄位 {f}");

        Assert.True(double.TryParse(info.GetProperty("used_memory_human").GetString()!.TrimEnd('M'), out _));
        Assert.True(d.GetProperty("dbSize").GetInt64() >= 0);
        Assert.Equal(JsonValueKind.Array, d.GetProperty("commandStats").ValueKind);
    }

    [Fact]
    public void Redis_info_is_flattened_and_commandstats_become_chart_data()
    {
        var (info, stats) = RedisCacheService.FlattenInfo(
        [
            ("Server", "redis_version", "7.2.4"),
            ("Server", "tcp_port", "6379"),
            ("Memory", "used_memory_human", "1.20M"),
            ("Commandstats", "cmdstat_get", "calls=12,usec=34,usec_per_call=2.83"),
            ("Commandstats", "cmdstat_set", "calls=3,usec=9,usec_per_call=3.00"),
            ("Commandstats", "cmdstat_broken", "garbage")
        ]);

        Assert.Equal("7.2.4", info["redis_version"]);
        Assert.Equal("1.20M", info["used_memory_human"]);
        Assert.DoesNotContain(info.Keys, k => k.StartsWith("cmdstat_"));
        Assert.Equal([("get", 12L), ("set", 3L)], stats.Select(s => (s.Name, s.Value)).ToArray());
    }
}
