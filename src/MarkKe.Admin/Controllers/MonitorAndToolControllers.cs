using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MarkKe.Common.Abstractions;
using MarkKe.Common.Constants;
using MarkKe.Common.Core.Domain;
using MarkKe.Common.Core.Page;
using MarkKe.Admin.Monitoring;
using MarkKe.Common.Utils;
using MarkKe.Data.Entities;
using MarkKe.Framework.Aspect;
using MarkKe.Framework.Security;
using MarkKe.Generator;
using MarkKe.Quartz;
using MarkKe.System.Services;

namespace MarkKe.Admin.Controllers;

[Authorize]
[ApiController]
[Route("monitor/operlog")]
public class SysOperlogController : ControllerBase
{
    private readonly SysLogService _logService;
    public SysOperlogController(SysLogService logService) => _logService = logService;

    [RequirePermission("monitor:operlog:list")]
    [HttpGet("list")]
    public async Task<IActionResult> List([FromQuery] SysOperLog query, [FromQuery] PageQuery page)
        => Ok(await _logService.SelectOperLogPageAsync(query, page));

    [RequirePermission("monitor:operlog:remove")]
    [HttpDelete("{operIds}")]
    public async Task<IActionResult> Remove(string operIds)
    {
        var ids = operIds.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(long.Parse).ToArray();
        await _logService.DeleteOperLogByIdsAsync(ids);
        return Ok(AjaxResult.Success());
    }

    [RequirePermission("monitor:operlog:remove")]
    [HttpDelete("clean")]
    public async Task<IActionResult> Clean()
    {
        await _logService.CleanOperLogAsync();
        return Ok(AjaxResult.Success());
    }
}

[Authorize]
[ApiController]
[Route("monitor/logininfor")]
public class SysLogininforController : ControllerBase
{
    private readonly SysLogService _logService;
    private readonly ICacheService _cache;

    public SysLogininforController(SysLogService logService, ICacheService cache)
    {
        _logService = logService;
        _cache = cache;
    }

    [RequirePermission("monitor:logininfor:list")]
    [HttpGet("list")]
    public async Task<IActionResult> List([FromQuery] SysLogininfor query, [FromQuery] PageQuery page)
        => Ok(await _logService.SelectLogininforPageAsync(query, page));

    [RequirePermission("monitor:logininfor:remove")]
    [HttpDelete("{infoIds}")]
    public async Task<IActionResult> Remove(string infoIds)
    {
        var ids = infoIds.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(long.Parse).ToArray();
        await _logService.DeleteLogininforByIdsAsync(ids);
        return Ok(AjaxResult.Success());
    }

    [RequirePermission("monitor:logininfor:remove")]
    [HttpDelete("clean")]
    public async Task<IActionResult> Clean()
    {
        await _logService.CleanLogininforAsync();
        return Ok(AjaxResult.Success());
    }

    [RequirePermission("monitor:logininfor:unlock")]
    [HttpGet("unlock/{userName}")]
    public async Task<IActionResult> Unlock(string userName)
    {
        await _cache.RemoveAsync(MarkKeConstants.PwdErrCntKey + userName);
        return Ok(AjaxResult.Success());
    }
}

[Authorize]
[ApiController]
[Route("monitor/online")]
public class SysUserOnlineController : ControllerBase
{
    private readonly SysOnlineService _onlineService;
    public SysUserOnlineController(SysOnlineService onlineService) => _onlineService = onlineService;

    [RequirePermission("monitor:online:list")]
    [HttpGet("list")]
    public async Task<IActionResult> List([FromQuery] string? ipaddr, [FromQuery] string? userName)
    {
        var list = await _onlineService.GetOnlineUsersAsync(ipaddr, userName);
        return Ok(new TableDataInfo(list, list.Count));
    }

    [RequirePermission("monitor:online:forceLogout")]
    [Log(Title = "線上使用者", BusinessType = BusinessType.Force)]
    [HttpDelete("{tokenId}")]
    public async Task<IActionResult> ForceLogout(string tokenId)
    {
        await _onlineService.ForceLogoutAsync(tokenId);
        return Ok(AjaxResult.Success());
    }
}

[Authorize]
[ApiController]
[Route("monitor/server")]
public class ServerController : ControllerBase
{
    private readonly IHostEnvironment _env;
    public ServerController(IHostEnvironment env) => _env = env;

    private const double MB = 1024.0 * 1024.0;
    private const double GB = MB * 1024.0;

    /// <summary>
    /// 系統層（整台主機：CPU、實體記憶體、磁碟）＋ 應用程式層（本程序：CPU、記憶體、GC、執行緒）。
    /// 系統層在不支援的平台回傳 null，前端顯示「不支援」。
    /// </summary>
    [RequirePermission("monitor:server:list")]
    [HttpGet]
    public async Task<IActionResult> GetInfo()
    {
        var proc = Process.GetCurrentProcess();

        // 取樣兩次（間隔 250ms）才算得出「這段時間」的 CPU 使用率
        var cpu1 = SystemMetrics.ReadCpu();
        var procCpu1 = proc.TotalProcessorTime;
        var sw = Stopwatch.StartNew();
        await Task.Delay(250);
        var cpu2 = SystemMetrics.ReadCpu();
        proc.Refresh();
        var procCpu2 = proc.TotalProcessorTime;
        sw.Stop();

        var cpuUsage = SystemMetrics.Diff(cpu1, cpu2);
        var procCpuPct = Math.Clamp(
            (procCpu2 - procCpu1).TotalMilliseconds / (sw.Elapsed.TotalMilliseconds * Environment.ProcessorCount) * 100.0, 0, 100);

        var gc = GC.GetGCMemoryInfo();
        var gcAvailableMb = gc.TotalAvailableMemoryBytes / MB;      // 容器內會是容器上限
        var workingSetMb = proc.WorkingSet64 / MB;
        var sysMem = SystemMetrics.ReadMemory();

        var drives = DriveInfo.GetDrives().Where(d => d.IsReady).Select(d => new
        {
            dirName = d.Name,
            sysTypeName = d.DriveFormat,
            typeName = d.DriveType.ToString(),
            total = $"{Math.Round(d.TotalSize / GB, 2)} GB",
            free = $"{Math.Round(d.AvailableFreeSpace / GB, 2)} GB",
            used = $"{Math.Round((d.TotalSize - d.AvailableFreeSpace) / GB, 2)} GB",
            usage = Math.Round((d.TotalSize - d.AvailableFreeSpace) * 100.0 / Math.Max(1, d.TotalSize), 2)
        }).ToList();

        var uptime = DateTime.Now - proc.StartTime;
        return Ok(AjaxResult.Success(new
        {
            // ---- 系統層 ----
            cpu = new
            {
                cpuNum = Environment.ProcessorCount,
                supported = cpuUsage is not null,
                used = cpuUsage?.User, sys = cpuUsage?.Sys, wait = cpuUsage?.Wait, free = cpuUsage?.Free
            },
            mem = new
            {
                supported = sysMem is not null,
                total = sysMem is { } m1 ? Math.Round(m1.Total / GB, 2) : (double?)null,
                used = sysMem is { } m2 ? Math.Round(m2.Used / GB, 2) : (double?)null,
                free = sysMem is { } m3 ? Math.Round(m3.Available / GB, 2) : (double?)null,
                usage = sysMem is { Total: > 0 } m4 ? Math.Round(m4.Used * 100.0 / m4.Total, 2) : (double?)null
            },
            sys = new
            {
                computerName = Environment.MachineName,
                osName = RuntimeInformation.OSDescription,
                osArch = RuntimeInformation.OSArchitecture.ToString(),
                userDir = AppContext.BaseDirectory,
                computerIp = GetLocalIp()
            },
            sysFiles = drives,

            // ---- 應用程式層（.NET 程序）----
            runtime = new
            {
                name = ".NET",
                version = Environment.Version.ToString(),
                framework = RuntimeInformation.FrameworkDescription,
                home = global::System.Runtime.InteropServices.RuntimeEnvironment.GetRuntimeDirectory(),
                environment = _env.EnvironmentName,
                processId = proc.Id,
                startTime = proc.StartTime.ToString("yyyy-MM-dd HH:mm:ss"),
                runTime = $"{(int)uptime.TotalDays}天{uptime.Hours}小時{uptime.Minutes}分",
                inputArgs = string.Join(' ', Environment.GetCommandLineArgs().Skip(1)),
                cpuUsage = Math.Round(procCpuPct, 2),
                threadCount = proc.Threads.Count,
                threadPoolThreads = ThreadPool.ThreadCount,
                handleCount = proc.HandleCount,
                gcMode = global::System.Runtime.GCSettings.IsServerGC ? "伺服器 GC" : "工作站 GC",
                gcGen0 = GC.CollectionCount(0),
                gcGen1 = GC.CollectionCount(1),
                gcGen2 = GC.CollectionCount(2),
                gcHeapMb = Math.Round(GC.GetTotalMemory(false) / MB, 2),
                mem = new
                {
                    total = Math.Round(gcAvailableMb, 2),
                    used = Math.Round(workingSetMb, 2),
                    free = Math.Round(Math.Max(0, gcAvailableMb - workingSetMb), 2),
                    usage = Math.Round(Math.Min(100, workingSetMb * 100.0 / Math.Max(1, gcAvailableMb)), 2)
                }
            }
        }));
    }

    /// <summary>第一個非回送、已啟用的 IPv4 位址；找不到就回 127.0.0.1。</summary>
    private static string GetLocalIp()
    {
        try
        {
            foreach (var nic in global::System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != global::System.Net.NetworkInformation.OperationalStatus.Up
                    || nic.NetworkInterfaceType == global::System.Net.NetworkInformation.NetworkInterfaceType.Loopback) continue;
                var ip = nic.GetIPProperties().UnicastAddresses
                    .FirstOrDefault(a => a.Address.AddressFamily == global::System.Net.Sockets.AddressFamily.InterNetwork);
                if (ip is not null) return ip.Address.ToString();
            }
        }
        catch { }
        return "127.0.0.1";
    }
}

[Authorize]
[ApiController]
[Route("monitor/cache")]
public class CacheController : ControllerBase
{
    private readonly ICacheService _cache;
    public CacheController(ICacheService cache) => _cache = cache;

    private static readonly List<object> CacheNames =
    [
        new { cacheName = MarkKeConstants.LoginTokenKey, remark = "使用者資訊" },
        new { cacheName = MarkKeConstants.SysConfigKey, remark = "設定資訊" },
        new { cacheName = MarkKeConstants.SysDictKey, remark = "資料字典" },
        new { cacheName = MarkKeConstants.CaptchaCodeKey, remark = "驗證碼" }
    ];

    [RequirePermission("monitor:cache:list")]
    [HttpGet]
    public async Task<IActionResult> GetInfo()
    {
        var s = await _cache.GetInfoAsync();
        return Ok(AjaxResult.Success(new { info = s.Info, dbSize = s.DbSize, commandStats = s.CommandStats }));
    }

    [RequirePermission("monitor:cache:list")]
    [HttpGet("getNames")]
    public IActionResult GetNames() => Ok(AjaxResult.Success(CacheNames));

    [RequirePermission("monitor:cache:list")]
    [HttpGet("getKeys/{cacheName}")]
    public async Task<IActionResult> GetKeys(string cacheName)
        => Ok(AjaxResult.Success(await _cache.GetKeysAsync($"{cacheName}*")));

    [RequirePermission("monitor:cache:list")]
    [HttpGet("getValue/{cacheName}/{cacheKey}")]
    public async Task<IActionResult> GetValue(string cacheName, string cacheKey)
    {
        var val = await _cache.GetAsync<object>(cacheKey);
        return Ok(AjaxResult.Success(new { cacheName, cacheKey, cacheValue = val?.ToString() ?? "" }));
    }

    [RequirePermission("monitor:cache:list")]
    [HttpDelete("clearCacheName/{cacheName}")]
    public async Task<IActionResult> ClearCacheName(string cacheName)
    {
        await _cache.RemoveByPrefixAsync(cacheName);
        return Ok(AjaxResult.Success());
    }

    [RequirePermission("monitor:cache:list")]
    [HttpDelete("clearCacheKey/{cacheKey}")]
    public async Task<IActionResult> ClearCacheKey(string cacheKey)
    {
        await _cache.RemoveAsync(cacheKey);
        return Ok(AjaxResult.Success());
    }

    [RequirePermission("monitor:cache:list")]
    [HttpDelete("clearCacheAll")]
    public async Task<IActionResult> ClearCacheAll()
    {
        var keys = await _cache.GetKeysAsync("*");
        foreach (var k in keys) await _cache.RemoveAsync(k);
        return Ok(AjaxResult.Success());
    }
}

[Authorize]
[ApiController]
[Route("monitor/job")]
public class SysJobController : ControllerBase
{
    private readonly SysJobService _jobService;
    public SysJobController(SysJobService jobService) => _jobService = jobService;
    private string CurrentUserName => (HttpContext.Items["LoginUser"] as LoginUser)?.User.UserName ?? "admin";

    [RequirePermission("monitor:job:list")]
    [HttpGet("list")]
    public async Task<IActionResult> List([FromQuery] SysJob job, [FromQuery] PageQuery page)
        => Ok(await _jobService.SelectJobPageAsync(job, page));

    [RequirePermission("monitor:job:query")]
    [HttpGet("{jobId:long}")]
    public async Task<IActionResult> GetInfo(long jobId)
        => Ok(AjaxResult.Success(await _jobService.SelectJobByIdAsync(jobId)));

    [RequirePermission("monitor:job:add")]
    [HttpPost]
    public async Task<IActionResult> Add([FromBody] SysJob job)
    {
        job.CreateBy = CurrentUserName;
        await _jobService.InsertJobAsync(job);
        return Ok(AjaxResult.Success());
    }

    [RequirePermission("monitor:job:edit")]
    [HttpPut]
    public async Task<IActionResult> Edit([FromBody] SysJob job)
    {
        job.UpdateBy = CurrentUserName;
        await _jobService.UpdateJobAsync(job);
        return Ok(AjaxResult.Success());
    }

    [RequirePermission("monitor:job:changeStatus")]
    [HttpPut("changeStatus")]
    public async Task<IActionResult> ChangeStatus([FromBody] SysJob job)
    {
        await _jobService.ChangeStatusAsync(job.JobId, job.Status);
        return Ok(AjaxResult.Success());
    }

    [RequirePermission("monitor:job:changeStatus")]
    [HttpPut("run")]
    public async Task<IActionResult> Run([FromBody] SysJob job)
    {
        await _jobService.RunOnceAsync(job.JobId);
        return Ok(AjaxResult.Success());
    }

    [RequirePermission("monitor:job:remove")]
    [HttpDelete("{jobIds}")]
    public async Task<IActionResult> Remove(string jobIds)
    {
        var ids = jobIds.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(long.Parse).ToArray();
        await _jobService.DeleteJobByIdsAsync(ids);
        return Ok(AjaxResult.Success());
    }
}

[Authorize]
[ApiController]
[Route("monitor/jobLog")]
public class SysJobLogController : ControllerBase
{
    private readonly SysJobService _jobService;
    public SysJobLogController(SysJobService jobService) => _jobService = jobService;

    [RequirePermission("monitor:job:list")]
    [HttpGet("list")]
    public async Task<IActionResult> List([FromQuery] SysJobLog jobLog, [FromQuery] PageQuery page)
        => Ok(await _jobService.SelectJobLogPageAsync(jobLog, page));

    [RequirePermission("monitor:job:remove")]
    [HttpDelete("{jobLogIds}")]
    public async Task<IActionResult> Remove(string jobLogIds)
    {
        var ids = jobLogIds.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(long.Parse).ToArray();
        await _jobService.DeleteJobLogByIdsAsync(ids);
        return Ok(AjaxResult.Success());
    }

    [RequirePermission("monitor:job:remove")]
    [HttpDelete("clean")]
    public async Task<IActionResult> Clean()
    {
        await _jobService.CleanJobLogAsync();
        return Ok(AjaxResult.Success());
    }
}

[Authorize]
[ApiController]
[Route("tool/gen")]
public class GenController : ControllerBase
{
    private readonly GenTableService _genService;
    public GenController(GenTableService genService) => _genService = genService;
    private LoginUser? CurrentUser => HttpContext.Items["LoginUser"] as LoginUser;
    private string CurrentUserName => CurrentUser?.User.UserName ?? "admin";

    [RequirePermission("tool:gen:list")]
    [HttpGet("list")]
    public async Task<IActionResult> GenList([FromQuery] GenTable genTable, [FromQuery] PageQuery page)
        => Ok(await _genService.SelectGenTablePageAsync(genTable, page));

    [RequirePermission("tool:gen:list")]
    [HttpGet("db/list")]
    public async Task<IActionResult> DataList([FromQuery] string? tableName, [FromQuery] string? tableComment, [FromQuery] PageQuery page)
        => Ok(await _genService.SelectDbTableListAsync(tableName, tableComment, page));

    [RequirePermission("tool:gen:query")]
    [HttpGet("{tableId:long}")]
    public async Task<IActionResult> GetInfo(long tableId)
    {
        var table = await _genService.SelectGenTableByIdAsync(tableId);
        return Ok(AjaxResult.Success(new { info = table, rows = table?.Columns ?? new List<GenTableColumn>(), tables = await _genService.SelectAllAsync() }));
    }

    [RequirePermission("tool:gen:edit")]
    [Log(Title = "程式碼產生", BusinessType = BusinessType.Update)]
    [HttpPut]
    public async Task<IActionResult> EditSave([FromBody] GenTable genTable)
    {
        await _genService.UpdateGenTableAsync(genTable, CurrentUserName);
        return Ok(AjaxResult.Success());
    }

    [RequirePermission("tool:gen:import")]
    [Log(Title = "程式碼產生", BusinessType = BusinessType.Import)]
    [HttpPost("importTable")]
    public async Task<IActionResult> ImportTableSave([FromQuery] string tables)
    {
        await _genService.ImportTablesAsync(tables.Split(',', StringSplitOptions.RemoveEmptyEntries), CurrentUserName);
        return Ok(AjaxResult.Success());
    }

    /// <summary>以 SQL 建立資料表並匯入；等同執行 DDL，僅超級管理員可用。</summary>
    [RequirePermission("tool:gen:import")]
    [Log(Title = "建立資料表", BusinessType = BusinessType.Other)]
    [HttpPost("createTable")]
    public async Task<IActionResult> CreateTable([FromQuery] string sql)
    {
        if (!SecurityUtils.IsAdmin(CurrentUser?.UserId)) return Ok(AjaxResult.Error(403, "只有超級管理員可以建立資料表"));
        var name = await _genService.CreateTableAsync(sql, CurrentUserName);
        return Ok(AjaxResult.Success($"建立資料表成功：{name}"));
    }

    [RequirePermission("tool:gen:remove")]
    [Log(Title = "程式碼產生", BusinessType = BusinessType.Delete)]
    [HttpDelete("{tableIds}")]
    public async Task<IActionResult> Remove(string tableIds)
    {
        var ids = tableIds.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(long.Parse).ToArray();
        await _genService.DeleteGenTableByIdsAsync(ids);
        return Ok(AjaxResult.Success());
    }

    [RequirePermission("tool:gen:preview")]
    [HttpGet("preview/{tableId:long}")]
    public async Task<IActionResult> Preview(long tableId)
        => Ok(AjaxResult.Success(await _genService.PreviewCodeAsync(tableId)));

    /// <summary>產生到伺服器自訂路徑（限 Generator:OutputRoot 之下）。</summary>
    [RequirePermission("tool:gen:code")]
    [Log(Title = "程式碼產生", BusinessType = BusinessType.GenCode)]
    [HttpGet("genCode/{tableName}")]
    public async Task<IActionResult> GenCode(string tableName)
    {
        var dir = await _genService.GenerateToDiskAsync(tableName);
        return Ok(AjaxResult.Success($"已產生到：{dir}"));
    }

    [RequirePermission("tool:gen:edit")]
    [Log(Title = "程式碼產生", BusinessType = BusinessType.Update)]
    [HttpGet("synchDb/{tableName}")]
    public async Task<IActionResult> SynchDb(string tableName)
    {
        await _genService.SynchDbAsync(tableName);
        return Ok(AjaxResult.Success());
    }

    [RequirePermission("tool:gen:code")]
    [Log(Title = "程式碼產生", BusinessType = BusinessType.GenCode)]
    [HttpGet("batchGenCode")]
    public async Task<IActionResult> BatchGenCode([FromQuery] string tables)
    {
        var bytes = await _genService.DownloadCodeZipAsync(tables.Split(',', StringSplitOptions.RemoveEmptyEntries));
        return File(bytes, "application/zip", "markke-code.zip");
    }
}
