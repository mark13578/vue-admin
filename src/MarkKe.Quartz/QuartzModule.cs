using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Quartz;
using MarkKe.Common.Core.Page;
using MarkKe.Data;
using MarkKe.Data.Entities;

namespace MarkKe.Quartz;

public class RyTask
{
    private readonly ILogger<RyTask> _logger;
    public RyTask(ILogger<RyTask> logger) => _logger = logger;

    public void RyNoParams() => _logger.LogInformation("執行無參數排程任務");
    public void RyParams(string param) => _logger.LogInformation("執行有參數排程任務：{Param}", param);
    public void RyMultipleParams(string s, bool b, long l, double d, int i)
        => _logger.LogInformation("執行多參數排程任務：{S}, {B}, {L}, {D}, {I}", s, b, l, d, i);
}

[DisallowConcurrentExecution]
public class MarkKeQuartzJob : IJob
{
    private readonly IServiceProvider _sp;
    public MarkKeQuartzJob(IServiceProvider sp) => _sp = sp;

    public async ValueTask Execute(IJobExecutionContext context, CancellationToken cancellationToken = default)
    {
        var jobName = context.MergedJobDataMap.GetString("JobName") ?? string.Empty;
        var jobGroup = context.MergedJobDataMap.GetString("JobGroup") ?? "DEFAULT";
        var invokeTarget = context.MergedJobDataMap.GetString("InvokeTarget") ?? string.Empty;
        var start = DateTime.UtcNow;

        string status = "0";
        string err = string.Empty;
        string msg = $"{jobName} 執行完成";

        try
        {
            using var scope = _sp.CreateScope();
            var task = scope.ServiceProvider.GetRequiredService<RyTask>();
            if (invokeTarget.Contains("ryMultipleParams", StringComparison.OrdinalIgnoreCase))
                task.RyMultipleParams("ry", true, 2000L, 316.50D, 100);
            else if (invokeTarget.Contains("ryParams", StringComparison.OrdinalIgnoreCase))
                task.RyParams("ry");
            else
                task.RyNoParams();
        }
        catch (Exception ex)
        {
            status = "1";
            err = ex.Message;
            msg = $"{jobName} 執行失敗";
        }

        try
        {
            using var scope = _sp.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<MarkKeDbContext>();
            db.SysJobLogs.Add(new SysJobLog
            {
                JobName = jobName,
                JobGroup = jobGroup,
                InvokeTarget = invokeTarget,
                JobMessage = msg,
                Status = status,
                ExceptionInfo = err,
                StartTime = start,
                EndTime = DateTime.UtcNow,
                CreateTime = DateTime.UtcNow
            });
            await db.SaveChangesAsync();
        }
        catch
        {
            // ignore log write failure
        }
    }
}

public class SysJobService
{
    private readonly MarkKeDbContext _db;
    private readonly ISchedulerFactory _schedulerFactory;

    public SysJobService(MarkKeDbContext db, ISchedulerFactory schedulerFactory)
    {
        _db = db;
        _schedulerFactory = schedulerFactory;
    }

    public async Task<TableDataInfo> SelectJobPageAsync(SysJob query, PageQuery page)
    {
        var q = _db.SysJobs.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(query.JobName)) q = q.Where(j => j.JobName.Contains(query.JobName));
        if (!string.IsNullOrWhiteSpace(query.JobGroup)) q = q.Where(j => j.JobGroup == query.JobGroup);
        if (!string.IsNullOrWhiteSpace(query.Status)) q = q.Where(j => j.Status == query.Status);

        var total = await q.CountAsync();
        var rows = await q.OrderBy(j => j.JobId)
            .Skip((Math.Max(1, page.PageNum) - 1) * Math.Max(1, page.PageSize))
            .Take(Math.Max(1, page.PageSize))
            .ToListAsync();
        return new TableDataInfo(rows, total);
    }

    public async Task<SysJob?> SelectJobByIdAsync(long jobId)
        => await _db.SysJobs.AsNoTracking().FirstOrDefaultAsync(j => j.JobId == jobId);

    public async Task<int> InsertJobAsync(SysJob job)
    {
        job.Status = string.IsNullOrWhiteSpace(job.Status) ? "1" : job.Status;
        job.CreateTime = DateTime.UtcNow;
        _db.SysJobs.Add(job);
        var rows = await _db.SaveChangesAsync();
        await SyncQuartzJobAsync(job);
        return rows;
    }

    public async Task<int> UpdateJobAsync(SysJob job)
    {
        var existing = await _db.SysJobs.FirstOrDefaultAsync(j => j.JobId == job.JobId);
        if (existing is null) return 0;

        existing.JobName = job.JobName;
        existing.JobGroup = job.JobGroup;
        existing.InvokeTarget = job.InvokeTarget;
        existing.CronExpression = job.CronExpression;
        existing.MisfirePolicy = job.MisfirePolicy;
        existing.Concurrent = job.Concurrent;
        existing.Status = job.Status;
        existing.Remark = job.Remark;
        existing.UpdateBy = job.UpdateBy;
        existing.UpdateTime = DateTime.UtcNow;
        var rows = await _db.SaveChangesAsync();
        await SyncQuartzJobAsync(existing);
        return rows;
    }

    public async Task<int> ChangeStatusAsync(long jobId, string status)
    {
        var existing = await _db.SysJobs.FirstOrDefaultAsync(j => j.JobId == jobId);
        if (existing is null) return 0;
        existing.Status = status;
        existing.UpdateTime = DateTime.UtcNow;
        var rows = await _db.SaveChangesAsync();
        await SyncQuartzJobAsync(existing);
        return rows;
    }

    public async Task RunOnceAsync(long jobId)
    {
        var job = await SelectJobByIdAsync(jobId);
        if (job is null) return;
        var scheduler = await _schedulerFactory.GetScheduler();
        var key = new JobKey($"JOB_{job.JobId}", job.JobGroup);
        if (await scheduler.GetJobDetail(key) is null)
        {
            await SyncQuartzJobAsync(job);
        }
        var data = new JobDataMap
        {
            ["JobName"] = job.JobName,
            ["JobGroup"] = job.JobGroup,
            ["InvokeTarget"] = job.InvokeTarget
        };
        await scheduler.TriggerJob(key, data);
    }

    public async Task<int> DeleteJobByIdsAsync(long[] jobIds)
    {
        var items = await _db.SysJobs.Where(j => jobIds.Contains(j.JobId)).ToListAsync();
        var scheduler = await _schedulerFactory.GetScheduler();
        foreach (var item in items)
        {
            await scheduler.DeleteJob(new JobKey($"JOB_{item.JobId}", item.JobGroup));
        }
        _db.SysJobs.RemoveRange(items);
        return await _db.SaveChangesAsync();
    }

    public async Task<TableDataInfo> SelectJobLogPageAsync(SysJobLog query, PageQuery page)
    {
        var q = _db.SysJobLogs.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(query.JobName)) q = q.Where(x => x.JobName.Contains(query.JobName));
        if (!string.IsNullOrWhiteSpace(query.JobGroup)) q = q.Where(x => x.JobGroup == query.JobGroup);
        if (!string.IsNullOrWhiteSpace(query.Status)) q = q.Where(x => x.Status == query.Status);

        var total = await q.CountAsync();
        var rows = await q.OrderByDescending(x => x.JobLogId)
            .Skip((Math.Max(1, page.PageNum) - 1) * Math.Max(1, page.PageSize))
            .Take(Math.Max(1, page.PageSize))
            .ToListAsync();
        return new TableDataInfo(rows, total);
    }

    public async Task<int> DeleteJobLogByIdsAsync(long[] ids)
    {
        var items = await _db.SysJobLogs.Where(x => ids.Contains(x.JobLogId)).ToListAsync();
        _db.SysJobLogs.RemoveRange(items);
        return await _db.SaveChangesAsync();
    }

    public async Task<int> CleanJobLogAsync() => await _db.SysJobLogs.ExecuteDeleteAsync();

    private static bool IsValidCron(string expression)
    {
        try { _ = new global::Quartz.CronExpression(expression); return true; }
        catch (FormatException) { return false; }
    }

    private async Task SyncQuartzJobAsync(SysJob job)
    {
        var scheduler = await _schedulerFactory.GetScheduler();
        var key = new JobKey($"JOB_{job.JobId}", job.JobGroup);
        await scheduler.DeleteJob(key);

        if (string.IsNullOrWhiteSpace(job.CronExpression) || !IsValidCron(job.CronExpression))
            return;

        var detail = JobBuilder.Create<MarkKeQuartzJob>()
            .WithIdentity(key)
            .StoreDurably()
            .UsingJobData("JobName", job.JobName)
            .UsingJobData("JobGroup", job.JobGroup)
            .UsingJobData("InvokeTarget", job.InvokeTarget)
            .Build();

        var trigger = TriggerBuilder.Create()
            .WithIdentity($"TRG_{job.JobId}", job.JobGroup)
            .WithCronSchedule(job.CronExpression)
            .Build();

        await scheduler.ScheduleJob(detail, trigger);
        if (job.Status == "1")
            await scheduler.PauseJob(key);
    }
}

public static class QuartzServiceExtensions
{
    public static IServiceCollection AddMarkKeQuartz(this IServiceCollection services)
    {
        services.AddQuartz();
        services.AddQuartzHostedService(q => q.WaitForJobsToComplete = true);
        services.AddScoped<RyTask>();
        services.AddScoped<SysJobService>();
        return services;
    }
}
