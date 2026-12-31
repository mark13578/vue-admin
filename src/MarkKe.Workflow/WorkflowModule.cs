using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using MarkKe.Common.Abstractions;
using MarkKe.Data;
using MarkKe.Framework.Extensions;
using MarkKe.Notify;

namespace MarkKe.Workflow;

/// <summary>簽核引擎。以內建的擴充模組方式載入。</summary>
public class WorkflowModule : IMarkKeExtension
{
    public string Name => "簽核引擎";
    public string Version => "1.0.0";

    public void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        services.AddDbContext<WorkflowDbContext>((sp, o) => o.UseMarkKeDatabase(sp, configuration));
        services.AddScoped<ApproverResolver>();
        services.AddScoped<WorkflowEngine>();
        services.AddScoped<IWorkflowService>(sp => sp.GetRequiredService<WorkflowEngine>());
        services.AddScoped<ITenantDataCleaner, WorkflowTenantCleaner>();
        services.AddHostedService<OverdueService>();

        // 可在「通知規則」選擇的事件；參數可用在範本（{{參數}}）與規則的「參數指定使用者」
        const string common = "instanceId,title,definition,businessKey,initiatorId,initiator,link";
        static string[] P(string extra) => (common + "," + extra).Split(',', StringSplitOptions.RemoveEmptyEntries);
        services.AddNotifyEvent("wf.started", "簽核：起單", P(""));
        services.AddNotifyEvent("wf.task", "簽核：新的待辦", P("taskId,node,assigneeId,assignee,dueTime,reason"));
        services.AddNotifyEvent("wf.vote", "簽核：會簽表態", P("node,voterId,voter,action,comment"));
        services.AddNotifyEvent("wf.returned", "簽核：退回", P("node,comment,returnTo,operatorId,operator"));
        services.AddNotifyEvent("wf.transferred", "簽核：轉交", P("taskId,node,assigneeId,assignee,fromUserId,fromUser,comment,dueTime"));
        services.AddNotifyEvent("wf.addsign", "簽核：加簽", P("taskId,node,assigneeId,assignee,fromUserId,fromUser,comment,dueTime"));
        services.AddNotifyEvent("wf.overdue", "簽核：待辦逾時", P("taskId,node,assigneeId,assignee,dueTime"));
        services.AddNotifyEvent("wf.paused", "簽核：流程暫停（找不到簽核人）", P("node,reason"));
        services.AddNotifyEvent("wf.finished", "簽核：結案", P("result,resultText"));
    }

    public async Task InitializeAsync(IServiceProvider services, CancellationToken ct)
    {
        await ExtensionTables.EnsureCreatedAsync(services.GetRequiredService<WorkflowDbContext>(), ct);

        await ExtensionMenus.EnsureAsync(services.GetRequiredService<MarkKeDbContext>(), parentMenuId: 0,
        [
            new ExtensionMenu
            {
                Name = "簽核中心", Type = "M", Path = "workflow", Icon = "guide", Order = 9,
                Children =
                [
                    Page("發起申請", "start", "workflow/start/index", "wf:start:list", "edit", 1),
                    Page("我的待辦", "todo", "workflow/todo/index", "wf:todo:list", "list", 2),
                    Page("我的已辦", "done", "workflow/done/index", "wf:done:list", "checkbox", 3),
                    Page("我發起的", "mine", "workflow/mine/index", "wf:mine:list", "documentation", 4),
                    Page("全部單據", "instance", "workflow/instance/index", "wf:instance:list", "monitor", 5,
                        ("單據查詢", "wf:instance:query"), ("恢復暫停", "wf:instance:resume"), ("重新指派待辦", "wf:task:reassign")),
                    Page("簽核報表", "report", "workflow/report/index", "wf:report:list", "chart", 7),
                    Page("個人簽核設定", "delegation", "workflow/delegation/index", "wf:delegation:list", "peoples", 4, ("代理設定", "wf:delegation:edit")),
                    Page("流程管理", "definition", "workflow/definition/index", "wf:definition:list", "tree", 6,
                        ("流程儲存", "wf:definition:edit"), ("流程發布", "wf:definition:publish"), ("流程刪除", "wf:definition:remove")),
                ]
            }
        ], ct);
    }

    private static ExtensionMenu Page(string name, string path, string component, string perms, string icon, int order, params (string Name, string Perms)[] buttons)
        => new()
        {
            Name = name, Type = "C", Path = path, Component = component, Perms = perms, Icon = icon, Order = order,
            Children = buttons.Select((b, i) => new ExtensionMenu { Name = b.Name, Type = "F", Perms = b.Perms, Order = i + 1 }).ToList()
        };
}

public class WorkflowTenantCleaner : ITenantDataCleaner
{
    private readonly WorkflowDbContext _db;
    public WorkflowTenantCleaner(WorkflowDbContext db) => _db = db;

    public async Task DeleteTenantDataAsync(long tenantId, CancellationToken ct = default)
    {
        await _db.Logs.IgnoreQueryFilters().Where(x => x.TenantId == tenantId).ExecuteDeleteAsync(ct);
        await _db.Tasks.IgnoreQueryFilters().Where(x => x.TenantId == tenantId).ExecuteDeleteAsync(ct);
        await _db.NodeInsts.IgnoreQueryFilters().Where(x => x.TenantId == tenantId).ExecuteDeleteAsync(ct);
        await _db.Instances.IgnoreQueryFilters().Where(x => x.TenantId == tenantId).ExecuteDeleteAsync(ct);
        await _db.Definitions.IgnoreQueryFilters().Where(x => x.TenantId == tenantId).ExecuteDeleteAsync(ct);
    }
}

/// <summary>每 5 分鐘找出所有租戶逾時的待辦並發出通知。</summary>
public sealed class OverdueService : BackgroundService
{
    private readonly IServiceProvider _sp;
    private readonly ILogger<OverdueService> _log;
    public OverdueService(IServiceProvider sp, ILogger<OverdueService> log) { _sp = sp; _log = log; }

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try { await RunOnceAsync(ct); }
            catch (Exception ex) when (!ct.IsCancellationRequested) { _log.LogWarning(ex, "簽核逾時檢查失敗，下一輪再試"); }
            try { await Task.Delay(TimeSpan.FromMinutes(5), ct); } catch (OperationCanceledException) { }
        }
    }

    public async Task<int> RunOnceAsync(CancellationToken ct)
    {
        // 主資料庫（含所有共用資料庫的租戶）加上每個有專屬資料庫的租戶，逐一檢查；某一個失敗不影響其他
        var homes = new List<long> { TenantConstants.DefaultTenantId };
        if (_sp.GetService<MarkKe.Data.TenantConnectionRouter>() is { } router) homes.AddRange(router.DedicatedTenantIds);
        var total = 0;
        foreach (var home in homes)
        {
            try
            {
                List<long> tenants;
                using (var scope = _sp.CreateScope())
                {
                    if (scope.ServiceProvider.GetRequiredService<ITenantContext>() is TenantContext hc) hc.Use(home);
                    var db = scope.ServiceProvider.GetRequiredService<WorkflowDbContext>();
                    var now = DateTime.UtcNow;
                    tenants = await db.Tasks.IgnoreQueryFilters().Where(t => t.Status == "pending" && !t.Reminded && t.DueTime != null && t.DueTime < now).Select(t => t.TenantId).Distinct().ToListAsync(ct);
                }
                foreach (var tenantId in tenants)
                {
                    using var scope = _sp.CreateScope();
                    if (scope.ServiceProvider.GetRequiredService<ITenantContext>() is TenantContext tc) tc.Use(tenantId);
                    total += await scope.ServiceProvider.GetRequiredService<IWorkflowService>().ProcessOverdueAsync(ct);
                }
            }
            catch (Exception ex) when (!ct.IsCancellationRequested) { _log.LogWarning(ex, "租戶 {Tenant} 的簽核逾時檢查失敗", home); }
        }
        return total;
    }
}
