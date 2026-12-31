using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using MarkKe.Common.Constants;
using MarkKe.Common.Exceptions;
using MarkKe.Data;
using MarkKe.Notify;

namespace MarkKe.Workflow;

public sealed class StartRequest
{
    /// <summary>流程代碼（使用目前已發布的版本）。</summary>
    public string DefinitionCode { get; set; } = "";
    public long InitiatorId { get; set; }
    public string Title { get; set; } = "";
    /// <summary>表單資料：條件分支與「表單欄位」簽核人會讀它。</summary>
    public Dictionary<string, object?>? Data { get; set; }
    public string? BusinessKey { get; set; }
    /// <summary>業務單號（選填），顯示在單據列表與明細。</summary>
    public string? DocNo { get; set; }
}

public static class WfActions
{
    public const string Approve = "approve";
    public const string ReturnPrevious = "returnPrevious";
    public const string ReturnInitiator = "returnInitiator";
    public const string Reject = "reject";
    public const string Transfer = "transfer";
    public const string AddSign = "addSign";
    public const string Resubmit = "resubmit";
}

public sealed class TaskActionRequest
{
    public string Action { get; set; } = "";
    public string? Comment { get; set; }
    /// <summary>轉交的對象。</summary>
    public long? ToUserId { get; set; }
    /// <summary>加簽的對象。</summary>
    public List<long>? UserIds { get; set; }
    /// <summary>重新送出時可一併更新表單資料（只覆蓋有給的欄位）。</summary>
    public Dictionary<string, object?>? Data { get; set; }
}

/// <summary>單據結束時（核准、否決、撤回）通知其他模組；實作並註冊成 <c>IWorkflowListener</c> 即可接收。</summary>
public interface IWorkflowListener
{
    Task OnFinishedAsync(WfInstance instance, string result, CancellationToken ct);
}

/// <summary>處理待辦前的檢查（例如必填欄位）。擲出 <c>ServiceException</c> 即擋下這次操作。</summary>
public interface IWorkflowActionGuard
{
    Task BeforeActAsync(WfInstance instance, WfTask task, WfNode? node, TaskActionRequest request, CancellationToken ct);
}

/// <summary>讀取單據明細時過濾表單資料（例如隱藏這一關看不到的欄位）。</summary>
public interface IWorkflowDataFilter
{
    Task<Dictionary<string, object?>> FilterAsync(WfInstance instance, long viewerId, Dictionary<string, object?> data, CancellationToken ct);
}

/// <summary>簽核引擎對外的介面。開發人員在程式裡注入使用：起單、處理待辦、撤回。</summary>
public interface IWorkflowService
{
    Task<WfInstance> StartAsync(StartRequest request, CancellationToken ct = default);
    Task ActAsync(long taskId, long userId, TaskActionRequest request, CancellationToken ct = default);
    Task WithdrawAsync(long instanceId, long userId, string? comment, CancellationToken ct = default);
    /// <summary>管理員處理「暫停」的單據：重新找簽核人，或直接指定簽核人。</summary>
    Task ResumeAsync(long instanceId, long adminUserId, IReadOnlyList<long>? assignTo, CancellationToken ct = default);
    /// <summary>找出逾時未處理的待辦並發出逾時通知（每個待辦只通知一次）；回傳筆數。</summary>
    Task<int> ProcessOverdueAsync(CancellationToken ct = default);
    /// <summary>組織異動／離職：把某人所有待辦（含等待中）改交給另一人；回傳 (已轉、略過) 筆數。略過 = 對方在同一關已有待辦。</summary>
    Task<(int Moved, int Skipped)> ReassignAsync(long fromUserId, long toUserId, long operatorId, string? comment, CancellationToken ct = default);
}

public class WorkflowEngine : IWorkflowService
{
    private readonly WorkflowDbContext _db;
    private readonly MarkKeDbContext _core;
    private readonly ApproverResolver _resolver;
    private readonly IServiceProvider _sp;
    private readonly ILogger<WorkflowEngine> _log;

    public WorkflowEngine(WorkflowDbContext db, MarkKeDbContext core, ApproverResolver resolver, IServiceProvider sp, ILogger<WorkflowEngine> log)
    { _db = db; _core = core; _resolver = resolver; _sp = sp; _log = log; }

    private static readonly JsonSerializerOptions Json = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    // ================================================================ 起單
    public Task<WfInstance> StartAsync(StartRequest req, CancellationToken ct = default) => StartCoreAsync(req, null, null, ct);

    private async Task<WfInstance> StartCoreAsync(StartRequest req, long? parentInstanceId, long? parentNodeInstId, CancellationToken ct)
    {
        var title = (req.Title ?? "").Trim();
        if (title.Length is 0 or > 200) throw new ServiceException("標題必填，最長 200 字");
        var def = await _db.Definitions.AsNoTracking().Where(d => d.Code == req.DefinitionCode && d.Status == "1").OrderByDescending(d => d.Version).FirstOrDefaultAsync(ct)
                  ?? throw new ServiceException($"找不到已發布的流程：{req.DefinitionCode}");
        var user = await _core.SysUsers.AsNoTracking().FirstOrDefaultAsync(u => u.UserId == req.InitiatorId && u.DelFlag == MarkKeConstants.DelFlagExist, ct)
                   ?? throw new ServiceException("起單人不存在");
        var graph = WfGraph.Parse(def.GraphJson);

        var inst = new WfInstance
        {
            DefinitionId = def.DefinitionId, DefinitionCode = def.Code, DefinitionName = def.Name, Version = def.Version, Title = title, BusinessKey = req.BusinessKey, DocNo = string.IsNullOrWhiteSpace(req.DocNo) ? null : req.DocNo.Trim(),
            InitiatorId = user.UserId, InitiatorDeptId = user.DeptId, DataJson = JsonSerializer.Serialize(req.Data ?? new(), Json), StartTime = DateTime.UtcNow,
            ParentInstanceId = parentInstanceId, ParentNodeInstId = parentNodeInstId
        };
        _db.Instances.Add(inst);
        await _db.SaveChangesAsync(ct);
        await LogAsync(inst, null, null, user.UserId, "start", null, ct);
        await PublishAsync("wf.started", inst, null, ct: ct);

        await EnterAsync(inst, graph, graph.Start!.Id, null, ct);
        await _db.SaveChangesAsync(ct);
        return inst;
    }

    // ================================================================ 處理待辦
    public Task ActAsync(long taskId, long userId, TaskActionRequest req, CancellationToken ct = default) => ActCoreAsync(taskId, userId, req, false, ct);

    /// <param name="system">系統代為處理（逾時自動處理）：不檢查是否本人，也不跑欄位必填等檢查。</param>
    private async Task ActCoreAsync(long taskId, long userId, TaskActionRequest req, bool system, CancellationToken ct)
    {
        var task = await _db.Tasks.FirstOrDefaultAsync(t => t.TaskId == taskId, ct) ?? throw new ServiceException("待辦不存在");
        if (!system && task.AssigneeId != userId) throw new ServiceException("這不是你的待辦");
        if (task.Status != "pending") throw new ServiceException("這筆待辦已處理或尚未輪到你");
        var inst = await _db.Instances.FirstAsync(i => i.InstanceId == task.InstanceId, ct);
        var comment = req.Comment?.Trim();
        if (comment is { Length: > 500 }) throw new ServiceException("意見最長 500 字");

        if (task.Kind == WfTaskKind.Resubmit)
        {
            if (req.Action != WfActions.Resubmit) throw new ServiceException("被退回的單據只能「重新送出」");
            await ResubmitAsync(inst, task, req, ct);
            return;
        }
        if (inst.Status != WfInstanceStatus.Running) throw new ServiceException(inst.Status == WfInstanceStatus.Paused ? "這張單暫停中，等管理員處理" : "這張單已結束");
        var graph = WfGraph.Parse((await _db.Definitions.AsNoTracking().FirstAsync(d => d.DefinitionId == inst.DefinitionId, ct)).GraphJson);
        var ni = await _db.NodeInsts.FirstAsync(n => n.NodeInstId == task.NodeInstId, ct);
        var isAddSign = task.Kind == WfTaskKind.AddSign;
        if (!system) foreach (var g in _sp.GetServices<IWorkflowActionGuard>()) await g.BeforeActAsync(inst, task, graph.Node(task.NodeId), req, ct);

        switch (req.Action)
        {
            case WfActions.Approve:
                task.Status = "approved"; task.Action = req.Action; task.Comment = comment; task.FinishTime = DateTime.UtcNow;
                await LogAsync(inst, task, ni, userId, "approve", comment, ct);
                if (isAddSign) { await ResumeParentIfDoneAsync(inst, task, ct); break; }
                await PublishVoteAsync(inst, ni, userId, "approve", comment, ct);
                await EvaluateNodeAsync(inst, graph, ni, ct);
                break;

            case WfActions.ReturnPrevious:
                task.Status = "returned"; task.Action = req.Action; task.Comment = comment; task.FinishTime = DateTime.UtcNow;
                await LogAsync(inst, task, ni, userId, "returnPrevious", comment, ct);
                if (isAddSign) { await ResumeParentIfDoneAsync(inst, task, ct); break; }       // 加簽的人「退回」= 把問題丟回原簽核人
                await PublishVoteAsync(inst, ni, userId, "returnPrevious", comment, ct);
                await ReturnAsync(inst, graph, ni, toInitiator: false, comment, userId, ct);
                break;

            case WfActions.ReturnInitiator:
                if (isAddSign) throw new ServiceException("加簽的人只能同意、退回（給原簽核人）或轉交");
                task.Status = "returned"; task.Action = req.Action; task.Comment = comment; task.FinishTime = DateTime.UtcNow;
                await LogAsync(inst, task, ni, userId, "returnInitiator", comment, ct);
                await PublishVoteAsync(inst, ni, userId, "returnInitiator", comment, ct);
                await ReturnAsync(inst, graph, ni, toInitiator: true, comment, userId, ct);
                break;

            case WfActions.Reject:
                if (isAddSign) throw new ServiceException("加簽的人只能同意、退回（給原簽核人）或轉交");
                task.Status = "rejected"; task.Action = req.Action; task.Comment = comment; task.FinishTime = DateTime.UtcNow;
                await LogAsync(inst, task, ni, userId, "reject", comment, ct);
                await PublishVoteAsync(inst, ni, userId, "reject", comment, ct);
                await FinishAsync(inst, WfInstanceStatus.Rejected, ct);
                break;

            case WfActions.Transfer:
                await TransferAsync(inst, task, ni, req.ToUserId, comment, ct);
                break;

            case WfActions.AddSign:
                if (isAddSign) throw new ServiceException("加簽的人不能再加簽");
                await AddSignAsync(inst, task, ni, req.UserIds, comment, ct);
                break;

            default:
                throw new ServiceException($"不支援的動作：{req.Action}");
        }
        await _db.SaveChangesAsync(ct);
    }

    // ================================================================ 節點進出
    /// <summary>流程走到某個節點。<paramref name="prev"/> 是之前最近一個簽核節點的紀錄編號（退回上一關用）。</summary>
    private async Task EnterAsync(WfInstance inst, WfGraph graph, string nodeId, long? prev, CancellationToken ct)
    {
        if (WfInstanceStatus.IsTerminal(inst.Status)) return;
        var node = graph.Node(nodeId) ?? throw new ServiceException($"流程圖缺少節點 {nodeId}");
        switch (node.Type)
        {
            case WfNodeTypes.Start:
                foreach (var e in graph.Out(node.Id).ToList()) await EnterAsync(inst, graph, e.To, prev, ct);
                break;
            case WfNodeTypes.End:
                await FinishAsync(inst, WfInstanceStatus.Approved, ct);
                break;
            case WfNodeTypes.Exclusive:
            {
                var form = FormData.Parse(inst.DataJson);
                var outs = graph.Out(node.Id).ToList();
                var pick = outs.FirstOrDefault(e => !e.IsDefault && form.Matches(e.Conditions)) ?? outs.FirstOrDefault(e => e.IsDefault);
                if (pick is null) { await PauseAsync(inst, null, node, $"條件分支「{node.Name}」沒有符合的出線，也沒有設定「其他情況」", ct); break; }
                await EnterAsync(inst, graph, pick.To, prev, ct);
                break;
            }
            case WfNodeTypes.ParallelSplit:
                foreach (var e in graph.Out(node.Id).ToList()) await EnterAsync(inst, graph, e.To, prev, ct);
                break;
            case WfNodeTypes.ParallelJoin:
            {
                var ni = await _db.NodeInsts.FirstOrDefaultAsync(n => n.InstanceId == inst.InstanceId && n.NodeId == node.Id && n.Status == "active", ct);
                if (ni is null)
                {
                    ni = new WfNodeInst { InstanceId = inst.InstanceId, NodeId = node.Id, NodeType = node.Type, NodeName = node.Name, PrevNodeInstId = prev };
                    _db.NodeInsts.Add(ni);
                }
                ni.Arrived++;
                if (prev is not null) ni.PrevNodeInstId = prev;
                await _db.SaveChangesAsync(ct);
                if (ni.Arrived >= graph.InCount(node.Id))
                {
                    ni.Status = "done"; ni.FinishTime = DateTime.UtcNow;
                    await _db.SaveChangesAsync(ct);
                    foreach (var e in graph.Out(node.Id).ToList()) await EnterAsync(inst, graph, e.To, ni.PrevNodeInstId, ct);
                }
                break;
            }
            case WfNodeTypes.Approval:
                await ActivateApprovalAsync(inst, graph, node, prev, ct);
                break;
            case WfNodeTypes.SubProcess:
                await StartSubProcessAsync(inst, node, prev, ct);
                break;
        }
    }

    // ================================================================ 子流程
    /// <summary>目前這張單在第幾層（主單 = 0）。</summary>
    private async Task<int> DepthOfAsync(WfInstance inst, CancellationToken ct)
    {
        var depth = 0; var cur = inst.ParentInstanceId;
        while (cur is { } id && depth <= WfNodeTypes.MaxSubDepth + 1)
        {
            depth++;
            cur = await _db.Instances.AsNoTracking().Where(i => i.InstanceId == id).Select(i => i.ParentInstanceId).FirstOrDefaultAsync(ct);
        }
        return depth;
    }

    private async Task StartSubProcessAsync(WfInstance inst, WfNode node, long? prev, CancellationToken ct)
    {
        var ni = new WfNodeInst { InstanceId = inst.InstanceId, NodeId = node.Id, NodeType = node.Type, NodeName = node.Name, PrevNodeInstId = prev };
        _db.NodeInsts.Add(ni);
        await _db.SaveChangesAsync(ct);

        if (await DepthOfAsync(inst, ct) >= WfNodeTypes.MaxSubDepth) { await PauseAsync(inst, ni, node, $"子流程最多只能巢狀 {WfNodeTypes.MaxSubDepth} 層", ct); return; }
        var code = node.SubDefinitionCode ?? "";
        if (!await _db.Definitions.AsNoTracking().AnyAsync(d => d.Code == code && d.Status == "1", ct)) { await PauseAsync(inst, ni, node, $"找不到已發布的子流程「{code}」", ct); return; }

        try
        {
            // 子單沿用起單人與目前的表單資料；不帶業務關聯（避免子單結束時去改主單對應的業務資料）
            var data = JsonSerializer.Deserialize<Dictionary<string, object?>>(inst.DataJson, Json) ?? new();
            var child = await StartCoreAsync(new StartRequest { DefinitionCode = code, InitiatorId = inst.InitiatorId, Title = Cut($"{inst.Title}（{(string.IsNullOrWhiteSpace(node.Name) ? "子流程" : node.Name)}）", 200), Data = data }, inst.InstanceId, ni.NodeInstId, ct);
            await LogAsync(inst, null, ni, null, "subStart", $"子單 #{child.InstanceId}", ct);
        }
        catch (ServiceException ex) { await PauseAsync(inst, ni, node, "無法起子單：" + ex.Message, ct); }
    }

    private static string Cut(string s, int max) => s.Length <= max ? s : s[..max];

    /// <summary>子單結束：同意 → 主單往下走；否決／撤回 → 依節點設定讓主單否決或退回起單人。主單已不在等這個子單（被退回、撤回…）就什麼都不做。</summary>
    private async Task OnChildFinishedAsync(WfInstance child, string result, CancellationToken ct)
    {
        if (child.ParentInstanceId is not { } pid || child.ParentNodeInstId is not { } pni) return;
        var parent = await _db.Instances.FirstOrDefaultAsync(i => i.InstanceId == pid, ct);
        var ni = await _db.NodeInsts.FirstOrDefaultAsync(n => n.NodeInstId == pni, ct);
        if (parent is null || ni is null || ni.Status != "active" || parent.Status != WfInstanceStatus.Running) return;
        var graph = WfGraph.Parse((await _db.Definitions.AsNoTracking().FirstAsync(d => d.DefinitionId == parent.DefinitionId, ct)).GraphJson);
        var node = graph.Node(ni.NodeId);
        if (node is null) return;

        if (result == WfInstanceStatus.Approved)
        {
            if (node.SubCopyBack)
            {
                var merged = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(parent.DataJson, Json) ?? new();
                foreach (var kv in JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(child.DataJson, Json) ?? new()) merged[kv.Key] = kv.Value;
                parent.DataJson = JsonSerializer.Serialize(merged, Json);
            }
            ni.Status = "done"; ni.FinishTime = DateTime.UtcNow;
            await LogAsync(parent, null, ni, null, "subApproved", $"子單 #{child.InstanceId} 核准", ct);
            foreach (var e in graph.Out(node.Id).ToList()) await EnterAsync(parent, graph, e.To, ni.PrevNodeInstId, ct);      // 子流程不算「上一關」（不能退回到它）
            await _db.SaveChangesAsync(ct);
            return;
        }

        var why = $"子單 #{child.InstanceId} {ResultText(result)}";
        await LogAsync(parent, null, ni, null, "subRejected", why, ct);
        if (node.SubOnReject == "return") await ReturnAsync(parent, graph, ni, true, why, child.InitiatorId, ct);
        else await FinishAsync(parent, WfInstanceStatus.Rejected, ct);
        await _db.SaveChangesAsync(ct);
    }

    private async Task ActivateApprovalAsync(WfInstance inst, WfGraph graph, WfNode node, long? prev, CancellationToken ct)
    {
        var ni = new WfNodeInst { InstanceId = inst.InstanceId, NodeId = node.Id, NodeType = node.Type, NodeName = node.Name, PrevNodeInstId = prev };
        _db.NodeInsts.Add(ni);
        await _db.SaveChangesAsync(ct);

        var res = await _resolver.ResolveAsync(node, inst, ct);
        if (res.NoneExist) { await PauseAsync(inst, ni, node, res.Problem ?? "找不到簽核人", ct); return; }
        if (res.OnlyInitiator)
        {
            ni.Status = "done"; ni.FinishTime = DateTime.UtcNow;
            await LogAsync(inst, null, ni, null, "skip", "簽核人就是起單人，自動略過", ct);
            await _db.SaveChangesAsync(ct);
            foreach (var e in graph.Out(node.Id).ToList()) await EnterAsync(inst, graph, e.To, prev, ct);    // 略過的關不算「上一關」
            return;
        }
        await CreateTasksAsync(inst, ni, node, res.Users, ct);
    }

    private async Task CreateTasksAsync(WfInstance inst, WfNodeInst ni, WfNode node, IEnumerable<long> users, CancellationToken ct)
    {
        var due = node.TimeoutHours > 0 ? DateTime.UtcNow.AddHours(node.TimeoutHours) : (DateTime?)null;
        var list = users.Distinct().ToList();
        var tasks = new List<WfTask>();
        foreach (var u in list)
        {
            var delegateId = await FindDelegateAsync(u, inst.DefinitionCode, list, ct);
            tasks.Add(new WfTask { InstanceId = inst.InstanceId, NodeInstId = ni.NodeInstId, NodeId = node.Id, NodeName = node.Name, AssigneeId = delegateId ?? u, OriginalAssigneeId = delegateId is null ? null : u, DueTime = due });
        }
        _db.Tasks.AddRange(tasks);
        await _db.SaveChangesAsync(ct);
        foreach (var t in tasks.Where(t => t.OriginalAssigneeId is not null)) await LogAsync(inst, t, ni, t.OriginalAssigneeId, "delegate", $"代理人 {t.AssigneeId} 代為簽核", ct);
        foreach (var t in tasks) await PublishAsync("wf.task", inst, t, ct: ct);
    }

    /// <summary>委託人目前有效的代理人；代理人本身停用、已是這一關的簽核人（避免同一人兩張待辦）、或就是委託人時不代理。</summary>
    private async Task<long?> FindDelegateAsync(long userId, string definitionCode, List<long> sameNodeUsers, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var d = await _db.Delegations.AsNoTracking().Where(x => x.UserId == userId && x.Enabled && x.StartTime <= now && x.EndTime >= now && (x.DefinitionCode == null || x.DefinitionCode == "" || x.DefinitionCode == definitionCode))
            .OrderByDescending(x => x.DefinitionCode != null && x.DefinitionCode != "").ThenByDescending(x => x.DelegationId).FirstOrDefaultAsync(ct);
        if (d is null || d.DelegateId == userId || sameNodeUsers.Contains(d.DelegateId)) return null;
        var ok = await _core.SysUsers.AsNoTracking().AnyAsync(u => u.UserId == d.DelegateId && u.Status == MarkKeConstants.Normal && u.DelFlag == MarkKeConstants.DelFlagExist, ct);
        return ok ? d.DelegateId : null;
    }

    /// <summary>簽核節點的某個待辦處理完後：看整個節點是否已達成（會簽全部同意、或簽任一人、比例達標）。</summary>
    private async Task EvaluateNodeAsync(WfInstance inst, WfGraph graph, WfNodeInst ni, CancellationToken ct)
    {
        if (ni.Status != "active") return;
        await _db.SaveChangesAsync(ct);
        var node = graph.Node(ni.NodeId)!;
        var primary = await _db.Tasks.Where(t => t.NodeInstId == ni.NodeInstId && t.Kind == WfTaskKind.Normal && t.Status != "transferred" && t.Status != "cancelled").ToListAsync(ct);
        var approved = primary.Count(t => t.Status == "approved");
        var total = primary.Count;
        var pass = total > 0 && node.Mode switch
        {
            "any" => approved >= 1,
            "ratio" => approved * 100 >= node.Ratio * total,
            _ => approved == total
        };
        if (!pass) return;

        await CancelOpenTasksAsync(ni.NodeInstId, ct);                         // 或簽／比例達標時，其餘人不用再簽
        ni.Status = "done"; ni.FinishTime = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);
        foreach (var e in graph.Out(node.Id).ToList()) await EnterAsync(inst, graph, e.To, ni.NodeInstId, ct);
    }

    // ================================================================ 退回
    private async Task ReturnAsync(WfInstance inst, WfGraph graph, WfNodeInst ni, bool toInitiator, string? comment, long byUser, CancellationToken ct)
    {
        WfNodeInst? target = null;
        if (!toInitiator && ni.PrevNodeInstId is { } pid) target = await _db.NodeInsts.AsNoTracking().FirstOrDefaultAsync(n => n.NodeInstId == pid, ct);
        await CancelAllOpenAsync(inst.InstanceId, ct);                          // 退回會取消同時進行中的其他分支

        if (target is null)                                                     // 沒有上一關（第一關）也一樣退給起單人
        {
            inst.Status = WfInstanceStatus.Returned;
            _db.Tasks.Add(new WfTask { InstanceId = inst.InstanceId, NodeInstId = ni.NodeInstId, NodeId = ni.NodeId, NodeName = "重新送出", AssigneeId = inst.InitiatorId, Kind = WfTaskKind.Resubmit });
            await _db.SaveChangesAsync(ct);
            await PublishAsync("wf.returned", inst, null, new() { ["node"] = ni.NodeName, ["comment"] = comment ?? "", ["returnTo"] = "initiator", ["operatorId"] = byUser.ToString() }, ct);
            return;
        }
        await PublishAsync("wf.returned", inst, null, new() { ["node"] = ni.NodeName, ["comment"] = comment ?? "", ["returnTo"] = "previous", ["operatorId"] = byUser.ToString() }, ct);
        await ActivateApprovalAsync(inst, graph, graph.Node(target.NodeId)!, target.PrevNodeInstId, ct);
    }

    private async Task ResubmitAsync(WfInstance inst, WfTask task, TaskActionRequest req, CancellationToken ct)
    {
        if (inst.Status != WfInstanceStatus.Returned) throw new ServiceException("這張單目前不是被退回的狀態");
        task.Status = "done"; task.Action = WfActions.Resubmit; task.Comment = req.Comment; task.FinishTime = DateTime.UtcNow;
        if (req.Data is { Count: > 0 })
        {
            var merged = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(inst.DataJson, Json) ?? new();
            foreach (var kv in req.Data) merged[kv.Key] = JsonSerializer.SerializeToElement(kv.Value, Json);
            inst.DataJson = JsonSerializer.Serialize(merged, Json);
        }
        inst.Status = WfInstanceStatus.Running;
        await LogAsync(inst, task, null, task.AssigneeId, "resubmit", req.Comment, ct);
        var graph = WfGraph.Parse((await _db.Definitions.AsNoTracking().FirstAsync(d => d.DefinitionId == inst.DefinitionId, ct)).GraphJson);
        await _db.SaveChangesAsync(ct);
        await EnterAsync(inst, graph, graph.Start!.Id, null, ct);
        await _db.SaveChangesAsync(ct);
    }

    // ================================================================ 轉交、加簽
    private async Task TransferAsync(WfInstance inst, WfTask task, WfNodeInst ni, long? toUserId, string? comment, CancellationToken ct)
    {
        if (toUserId is not { } to) throw new ServiceException("請選擇要轉交的對象");
        if (to == task.AssigneeId) throw new ServiceException("不能轉交給自己");
        if (!await _core.SysUsers.AnyAsync(u => u.UserId == to && u.Status == MarkKeConstants.Normal && u.DelFlag == MarkKeConstants.DelFlagExist, ct)) throw new ServiceException("轉交的對象不存在或已停用");
        if (await _db.Tasks.AnyAsync(t => t.NodeInstId == task.NodeInstId && t.AssigneeId == to && t.Status != "transferred" && t.Status != "cancelled", ct))
            throw new ServiceException("對方在這一關已經有待辦，不能再轉交給他");
        task.Status = "transferred"; task.Action = WfActions.Transfer; task.Comment = comment; task.FinishTime = DateTime.UtcNow;
        var next = new WfTask { InstanceId = task.InstanceId, NodeInstId = task.NodeInstId, NodeId = task.NodeId, NodeName = task.NodeName, AssigneeId = to, Kind = task.Kind, ParentTaskId = task.ParentTaskId, DueTime = task.DueTime };
        _db.Tasks.Add(next);
        // 原本在等這個人加簽結果的（他是加簽的人被轉走時）仍指向同一個原簽核人，不受影響；他自己是原簽核人且有加簽的人在簽時不能轉交
        await _db.SaveChangesAsync(ct);
        await LogAsync(inst, task, ni, task.AssigneeId, "transfer", $"轉交給 {to}" + (string.IsNullOrEmpty(comment) ? "" : "：" + comment), ct);
        await PublishAsync("wf.transferred", inst, next, new() { ["fromUserId"] = task.AssigneeId.ToString(), ["comment"] = comment ?? "" }, ct);
    }

    private async Task AddSignAsync(WfInstance inst, WfTask task, WfNodeInst ni, List<long>? userIds, string? comment, CancellationToken ct)
    {
        var ids = (userIds ?? []).Distinct().Where(u => u != task.AssigneeId).ToList();
        if (ids.Count == 0) throw new ServiceException("請選擇要加簽的人");
        if (ids.Count > 10) throw new ServiceException("一次最多加簽 10 人");
        var valid = await _core.SysUsers.AsNoTracking().Where(u => ids.Contains(u.UserId) && u.Status == MarkKeConstants.Normal && u.DelFlag == MarkKeConstants.DelFlagExist).Select(u => u.UserId).ToListAsync(ct);
        if (valid.Count != ids.Count) throw new ServiceException("有加簽的對象不存在或已停用");
        task.Status = "waiting"; task.Comment = comment;
        var children = valid.Select(u => new WfTask { InstanceId = task.InstanceId, NodeInstId = task.NodeInstId, NodeId = task.NodeId, NodeName = task.NodeName, AssigneeId = u, Kind = WfTaskKind.AddSign, ParentTaskId = task.TaskId, DueTime = task.DueTime }).ToList();
        _db.Tasks.AddRange(children);
        await _db.SaveChangesAsync(ct);
        await LogAsync(inst, task, ni, task.AssigneeId, "addSign", $"加簽 {string.Join("、", valid)}" + (string.IsNullOrEmpty(comment) ? "" : "：" + comment), ct);
        foreach (var c in children) await PublishAsync("wf.addsign", inst, c, new() { ["fromUserId"] = task.AssigneeId.ToString(), ["comment"] = comment ?? "" }, ct);
    }

    /// <summary>加簽的人都處理完了，原簽核人的待辦恢復。</summary>
    private async Task ResumeParentIfDoneAsync(WfInstance inst, WfTask child, CancellationToken ct)
    {
        await _db.SaveChangesAsync(ct);
        if (child.ParentTaskId is not { } pid) return;
        var open = await _db.Tasks.AnyAsync(t => t.ParentTaskId == pid && t.Kind == WfTaskKind.AddSign && (t.Status == "pending" || t.Status == "waiting"), ct);
        if (open) return;
        var parent = await _db.Tasks.FirstAsync(t => t.TaskId == pid, ct);
        if (parent.Status != "waiting") return;
        parent.Status = "pending";
        await _db.SaveChangesAsync(ct);
        await PublishAsync("wf.task", inst, parent, new() { ["reason"] = "加簽完成" }, ct);
    }

    // ================================================================ 結束、撤回、暫停
    private async Task FinishAsync(WfInstance inst, string result, CancellationToken ct)
    {
        await CancelAllOpenAsync(inst.InstanceId, ct);
        inst.Status = result; inst.EndTime = DateTime.UtcNow; inst.PauseReason = null;
        await LogAsync(inst, null, null, null, result, null, ct);
        await _db.SaveChangesAsync(ct);
        await PublishAsync("wf.finished", inst, null, new() { ["result"] = result, ["resultText"] = ResultText(result) }, ct);
        foreach (var l in _sp.GetServices<IWorkflowListener>())
            try { await l.OnFinishedAsync(inst, result, ct); }
            catch (Exception ex) { _log.LogError(ex, "簽核結束回呼失敗（單據 {Id}）", inst.InstanceId); }
        if (inst.ParentInstanceId is not null) await OnChildFinishedAsync(inst, result, ct);
    }

    public async Task WithdrawAsync(long instanceId, long userId, string? comment, CancellationToken ct = default)
    {
        var inst = await _db.Instances.FirstOrDefaultAsync(i => i.InstanceId == instanceId, ct) ?? throw new ServiceException("單據不存在");
        if (inst.InitiatorId != userId) throw new ServiceException("只有起單人可以撤回");
        if (WfInstanceStatus.IsTerminal(inst.Status)) throw new ServiceException("這張單已結束");
        await LogAsync(inst, null, null, userId, "withdraw", comment, ct);
        await FinishAsync(inst, WfInstanceStatus.Withdrawn, ct);
    }

    private async Task PauseAsync(WfInstance inst, WfNodeInst? ni, WfNode node, string reason, CancellationToken ct)
    {
        if (ni is null) { ni = new WfNodeInst { InstanceId = inst.InstanceId, NodeId = node.Id, NodeType = node.Type, NodeName = node.Name }; _db.NodeInsts.Add(ni); }
        ni.Status = "paused";
        inst.Status = WfInstanceStatus.Paused; inst.PauseReason = reason.Length > 300 ? reason[..300] : reason;
        await LogAsync(inst, null, ni, null, "pause", reason, ct);
        await _db.SaveChangesAsync(ct);
        var p = new Dictionary<string, string> { ["node"] = node.Name, ["reason"] = reason };
        var admins = await AdminRecipientsAsync(ct);
        var result = await PublishAsync("wf.paused", inst, null, p, ct, admins);
        // 沒有任何規則接這個事件時，仍要讓管理員知道（不然單據會默默卡住）
        if (result is not null && result.Deliveries.Count == 0 && admins.Count > 0 && _sp.GetService<INotifier>() is { } notifier)
            await notifier.SendAsync(new NotifyRequest
            {
                Recipients = admins, Channels = [NotifyChannels.InApp], EventCode = "wf.paused",
                Title = "簽核流程暫停", Content = $"「{inst.Title}」卡在「{node.Name}」：{reason}。請到簽核管理處理。"
            }, ct);
    }

    public async Task ResumeAsync(long instanceId, long adminUserId, IReadOnlyList<long>? assignTo, CancellationToken ct = default)
    {
        var inst = await _db.Instances.FirstOrDefaultAsync(i => i.InstanceId == instanceId, ct) ?? throw new ServiceException("單據不存在");
        if (inst.Status != WfInstanceStatus.Paused) throw new ServiceException("這張單不是暫停狀態");
        var graph = WfGraph.Parse((await _db.Definitions.AsNoTracking().FirstAsync(d => d.DefinitionId == inst.DefinitionId, ct)).GraphJson);
        var stuck = await _db.NodeInsts.Where(n => n.InstanceId == instanceId && n.Status == "paused").ToListAsync(ct);
        if (stuck.Count == 0) throw new ServiceException("找不到暫停的節點");
        inst.Status = WfInstanceStatus.Running; inst.PauseReason = null;
        await LogAsync(inst, null, null, adminUserId, "resume", assignTo is { Count: > 0 } ? $"指定簽核人 {string.Join("、", assignTo)}" : "重新尋找簽核人", ct);
        await _db.SaveChangesAsync(ct);
        foreach (var ni in stuck)
        {
            var node = graph.Node(ni.NodeId)!;
            if (node.Type == WfNodeTypes.Exclusive || node.Type == WfNodeTypes.SubProcess)   // 條件分支／子流程卡住：重新評估（多半是表單資料或流程已修正）
            {
                ni.Status = "done"; ni.FinishTime = DateTime.UtcNow;
                await _db.SaveChangesAsync(ct);
                await EnterAsync(inst, graph, node.Id, ni.PrevNodeInstId, ct);
                continue;
            }
            ni.Status = "active";
            if (assignTo is { Count: > 0 })
            {
                if (!await _core.SysUsers.AnyAsync(u => assignTo.Contains(u.UserId) && u.Status == MarkKeConstants.Normal && u.DelFlag == MarkKeConstants.DelFlagExist, ct)) throw new ServiceException("指定的簽核人不存在或已停用");
                await CreateTasksAsync(inst, ni, node, assignTo, ct);
                continue;
            }
            var res = await _resolver.ResolveAsync(node, inst, ct);
            if (res.NoneExist) { ni.Status = "paused"; inst.Status = WfInstanceStatus.Paused; inst.PauseReason = res.Problem; continue; }
            if (res.OnlyInitiator) { ni.Status = "done"; ni.FinishTime = DateTime.UtcNow; foreach (var e in graph.Out(node.Id).ToList()) await EnterAsync(inst, graph, e.To, ni.PrevNodeInstId, ct); continue; }
            await CreateTasksAsync(inst, ni, node, res.Users, ct);
        }
        await _db.SaveChangesAsync(ct);
        if (inst.Status == WfInstanceStatus.Paused) throw new ServiceException("仍然找不到簽核人，單據維持暫停：" + inst.PauseReason);
    }

    // ================================================================ 逾時
    public async Task<int> ProcessOverdueAsync(CancellationToken ct = default)
    {
        var now = DateTime.UtcNow;
        var dueIds = await _db.Tasks.AsNoTracking().Where(t => t.Status == "pending" && !t.Reminded && t.DueTime != null && t.DueTime < now).OrderBy(t => t.TaskId).Select(t => t.TaskId).Take(200).ToListAsync(ct);
        var handled = 0;
        foreach (var taskId in dueIds)
        {
            try
            {
                // 先「搶下」這筆待辦：只有把 Reminded 從 false 改成 true 成功的那一方才處理。
                // 背景檢查服務與手動觸發（或多台伺服器）同時跑時，同一筆不會被處理兩次。
                var claimed = await _db.Tasks.Where(x => x.TaskId == taskId && x.Status == "pending" && !x.Reminded)
                    .ExecuteUpdateAsync(s => s.SetProperty(x => x.Reminded, true), ct);
                if (claimed == 0) continue;
                var t = await _db.Tasks.AsNoTracking().FirstAsync(x => x.TaskId == taskId, ct);
                var inst = await _db.Instances.AsNoTracking().FirstAsync(i => i.InstanceId == t.InstanceId, ct);
                handled++;
                await PublishAsync("wf.overdue", inst, t, ct: ct);
                if (t.Kind != WfTaskKind.Resubmit && inst.Status == WfInstanceStatus.Running) await AutoHandleAsync(inst, t, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // 單筆失敗不影響其他待辦（已搶下的不會重複通知）
                _log.LogWarning(ex, "逾時處理失敗（待辦 {Task}）", taskId);
                _db.ChangeTracker.Clear();
            }
        }
        return handled;
    }

    /// <summary>逾時自動處理：依節點設定同意、退回起單人、否決，或轉給上級主管。失敗只記錄，單據維持原狀（已通知）。</summary>
    private async Task AutoHandleAsync(WfInstance inst, WfTask t, CancellationToken ct)
    {
        try
        {
            var def = await _db.Definitions.AsNoTracking().FirstAsync(d => d.DefinitionId == inst.DefinitionId, ct);
            var node = WfGraph.Parse(def.GraphJson).Node(t.NodeId);
            var action = node?.TimeoutAction ?? "notify";
            if (action == "notify") return;
            const string why = "（逾時自動處理）";
            TaskActionRequest req;
            switch (action)
            {
                case "approve": req = new() { Action = WfActions.Approve, Comment = "逾時自動同意" + why }; break;
                case "returnInitiator" when t.Kind == WfTaskKind.Normal: req = new() { Action = WfActions.ReturnInitiator, Comment = "逾時自動退回" + why }; break;
                case "reject" when t.Kind == WfTaskKind.Normal: req = new() { Action = WfActions.Reject, Comment = "逾時自動否決" + why }; break;
                case "escalate":
                    var boss = await FindEscalationAsync(t.AssigneeId, ct);
                    if (boss is null) { await LogAsync(inst, t, null, null, "autoSkip", "逾時要轉給上級主管，但找不到可用的主管，維持原狀", ct); return; }
                    req = new() { Action = WfActions.Transfer, ToUserId = boss, Comment = "逾時自動轉交上級主管" + why }; break;
                default: return;
            }
            await ActCoreAsync(t.TaskId, t.AssigneeId, req, true, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.LogWarning(ex, "逾時自動處理失敗（待辦 {Task}）", t.TaskId);
            _db.ChangeTracker.Clear();
        }
    }

    /// <summary>簽核人的上級主管：所屬部門的主管（本人不是主管時），否則往上層部門找；找不到回傳空。</summary>
    private async Task<long?> FindEscalationAsync(long userId, CancellationToken ct)
    {
        var deptId = await _core.SysUsers.AsNoTracking().Where(u => u.UserId == userId).Select(u => u.DeptId).FirstOrDefaultAsync(ct);
        if (deptId is not { } did) return null;
        var dept = await _core.SysDepts.AsNoTracking().FirstOrDefaultAsync(d => d.DeptId == did, ct);
        if (dept is null) return null;
        var chain = new List<long> { dept.DeptId };
        chain.AddRange(dept.Ancestors.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(long.Parse).Where(i => i != 0).Reverse());
        var depts = await _core.SysDepts.AsNoTracking().Where(d => chain.Contains(d.DeptId)).ToDictionaryAsync(d => d.DeptId, ct);
        foreach (var id in chain)
        {
            if (!depts.TryGetValue(id, out var d) || d.LeaderUserId is not { } leader || leader == userId) continue;
            if (await _core.SysUsers.AsNoTracking().AnyAsync(u => u.UserId == leader && u.Status == MarkKeConstants.Normal && u.DelFlag == MarkKeConstants.DelFlagExist, ct)) return leader;
        }
        return null;
    }

    // ================================================================ 組織異動：重新指派待辦
    public async Task<(int Moved, int Skipped)> ReassignAsync(long fromUserId, long toUserId, long operatorId, string? comment, CancellationToken ct = default)
    {
        if (fromUserId == toUserId) throw new ServiceException("來源與對象不能是同一人");
        if (!await _core.SysUsers.AnyAsync(u => u.UserId == toUserId && u.Status == MarkKeConstants.Normal && u.DelFlag == MarkKeConstants.DelFlagExist, ct)) throw new ServiceException("接手的人不存在或已停用");
        var tasks = await _db.Tasks.Where(t => t.AssigneeId == fromUserId && (t.Status == "pending" || t.Status == "waiting")).ToListAsync(ct);
        int moved = 0, skipped = 0;
        foreach (var t in tasks)
        {
            if (await _db.Tasks.AnyAsync(x => x.NodeInstId == t.NodeInstId && x.AssigneeId == toUserId && x.Status != "transferred" && x.Status != "cancelled", ct)) { skipped++; continue; }
            var inst = await _db.Instances.AsNoTracking().FirstAsync(i => i.InstanceId == t.InstanceId, ct);
            t.AssigneeId = toUserId; t.OriginalAssigneeId = null; t.Reminded = false;
            await LogAsync(inst, t, null, operatorId, "reassign", $"組織異動：待辦由 {fromUserId} 改交 {toUserId}" + (string.IsNullOrWhiteSpace(comment) ? "" : "：" + comment), ct);
            if (t.Status == "pending") await PublishAsync("wf.task", inst, t, ct: ct);
            moved++;
        }
        await _db.SaveChangesAsync(ct);
        return (moved, skipped);
    }

    // ================================================================ 工具
    private async Task CancelOpenTasksAsync(long nodeInstId, CancellationToken ct)
    {
        var open = await _db.Tasks.Where(t => t.NodeInstId == nodeInstId && (t.Status == "pending" || t.Status == "waiting")).ToListAsync(ct);
        foreach (var t in open) { t.Status = "cancelled"; t.FinishTime = DateTime.UtcNow; }
    }

    private async Task CancelAllOpenAsync(long instanceId, CancellationToken ct)
    {
        await _db.SaveChangesAsync(ct);
        var tasks = await _db.Tasks.Where(t => t.InstanceId == instanceId && (t.Status == "pending" || t.Status == "waiting")).ToListAsync(ct);
        foreach (var t in tasks) { t.Status = "cancelled"; t.FinishTime = DateTime.UtcNow; }
        var nodes = await _db.NodeInsts.Where(n => n.InstanceId == instanceId && (n.Status == "active" || n.Status == "paused")).ToListAsync(ct);
        foreach (var n in nodes) { n.Status = "cancelled"; n.FinishTime = DateTime.UtcNow; }
        await _db.SaveChangesAsync(ct);
        // 主單這一關被取消（退回、撤回、否決、結束）：還沒結束的子單一併撤回
        var subNodeIds = nodes.Where(n => n.NodeType == WfNodeTypes.SubProcess).Select(n => n.NodeInstId).ToList();
        if (subNodeIds.Count > 0)
        {
            var kids = await _db.Instances.Where(i => i.ParentNodeInstId != null && subNodeIds.Contains(i.ParentNodeInstId.Value)).ToListAsync(ct);
            foreach (var kid in kids.Where(k => !WfInstanceStatus.IsTerminal(k.Status)))
            {
                await LogAsync(kid, null, null, null, "withdraw", "主單已不再等待這張子單，自動撤回", ct);
                await FinishAsync(kid, WfInstanceStatus.Withdrawn, ct);
            }
        }
    }

    private async Task LogAsync(WfInstance inst, WfTask? task, WfNodeInst? ni, long? userId, string action, string? comment, CancellationToken ct)
    {
        _db.Logs.Add(new WfLog { InstanceId = inst.InstanceId, TaskId = task?.TaskId, NodeId = ni?.NodeId ?? task?.NodeId, NodeName = ni?.NodeName ?? task?.NodeName, UserId = userId, Action = action, Comment = comment is { Length: > 500 } ? comment[..500] : comment });
        await _db.SaveChangesAsync(ct);
    }

    private static string ResultText(string r) => r switch { WfInstanceStatus.Approved => "核准", WfInstanceStatus.Rejected => "否決", WfInstanceStatus.Withdrawn => "已撤回", _ => r };

    private async Task<List<NotifyRecipient>> AdminRecipientsAsync(CancellationToken ct)
    {
        var ids = await _core.SysUserRoles.AsNoTracking().Where(r => r.RoleId == 1).Select(r => r.UserId).ToListAsync(ct);
        if (!ids.Contains(1)) ids.Add(1);
        var active = await _core.SysUsers.AsNoTracking().Where(u => ids.Contains(u.UserId) && u.Status == MarkKeConstants.Normal && u.DelFlag == MarkKeConstants.DelFlagExist).Select(u => u.UserId).ToListAsync(ct);
        return active.Select(NotifyRecipient.User).ToList();
    }

    private async Task PublishVoteAsync(WfInstance inst, WfNodeInst ni, long voterId, string action, string? comment, CancellationToken ct)
    {
        // 「會簽表態」：同一關有多個人要簽時，每個人表態都通知（規則決定要不要送、送給誰）
        var count = await _db.Tasks.CountAsync(t => t.NodeInstId == ni.NodeInstId && t.Kind == WfTaskKind.Normal && t.Status != "transferred" && t.Status != "cancelled", ct);
        if (count < 2) return;
        await PublishAsync("wf.vote", inst, null, new() { ["node"] = ni.NodeName, ["voterId"] = voterId.ToString(), ["action"] = action, ["comment"] = comment ?? "" }, ct);
    }

    /// <summary>發出通知事件。沒有安裝／沒有規則時什麼都不做；通知失敗不會影響簽核本身。</summary>
    private async Task<NotifyResult?> PublishAsync(string code, WfInstance inst, WfTask? task, Dictionary<string, string>? extra = null, CancellationToken ct = default, IEnumerable<NotifyRecipient>? recipients = null)
    {
        var notifier = _sp.GetService<INotifier>();
        if (notifier is null) return null;
        var names = await _core.SysUsers.AsNoTracking().Where(u => u.UserId == inst.InitiatorId || (task != null && u.UserId == task.AssigneeId)).ToDictionaryAsync(u => u.UserId, u => u.NickName, ct);
        var p = new Dictionary<string, string>
        {
            ["instanceId"] = inst.InstanceId.ToString(), ["title"] = inst.Title, ["definition"] = inst.DefinitionName, ["businessKey"] = inst.BusinessKey ?? "",
            ["initiatorId"] = inst.InitiatorId.ToString(), ["initiator"] = names.GetValueOrDefault(inst.InitiatorId, ""),
            ["link"] = $"/workflow/todo?instanceId={inst.InstanceId}"
        };
        if (task is not null)
        {
            p["taskId"] = task.TaskId.ToString(); p["node"] = task.NodeName; p["assigneeId"] = task.AssigneeId.ToString(); p["assignee"] = names.GetValueOrDefault(task.AssigneeId, "");
            p["dueTime"] = task.DueTime?.ToLocalTime().ToString("yyyy-MM-dd HH:mm") ?? "";
        }
        if (extra is not null) foreach (var kv in extra) p[kv.Key] = kv.Value;
        // 額外參數裡的人員編號順便附上姓名：fromUserId→fromUser、voterId→voter、operatorId→operator
        foreach (var (idKey, nameKey) in new[] { ("fromUserId", "fromUser"), ("voterId", "voter"), ("operatorId", "operator") })
            if (p.TryGetValue(idKey, out var raw) && long.TryParse(raw, out var uid))
                p[nameKey] = await _core.SysUsers.AsNoTracking().Where(u => u.UserId == uid).Select(u => u.NickName).FirstOrDefaultAsync(ct) ?? "";
        try { return await notifier.PublishAsync(code, p, recipients, ct); }
        catch (Exception ex) { _log.LogError(ex, "簽核通知失敗（事件 {Code}，單據 {Id}）", code, inst.InstanceId); return null; }
    }
}
