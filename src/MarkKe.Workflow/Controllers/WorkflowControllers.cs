using Microsoft.Extensions.DependencyInjection;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using MarkKe.Common.Core.Domain;
using MarkKe.Common.Core.Page;
using MarkKe.Common.Exceptions;
using MarkKe.Data;
using MarkKe.Framework.Aspect;
using MarkKe.Framework.Security;

namespace MarkKe.Workflow.Controllers;

public abstract class WorkflowControllerBase : ControllerBase
{
    protected LoginUser? Me => HttpContext.Items["LoginUser"] as LoginUser;
    protected long MyUserId => Me?.UserId ?? throw new ServiceException("未登入");
    protected string MyName => Me?.User.UserName ?? "unknown";
    protected bool Has(string perm) => Me is not null && (Me.Permissions.Contains("*:*:*") || Me.Permissions.Contains(perm));

    protected static IActionResult Page<T>(IEnumerable<T> rows, long total) where T : notnull
        => new OkObjectResult(new TableDataInfo(rows.Cast<object>().ToList(), total));
    protected static int Skip(PageQuery p) => (Math.Max(p.PageNum, 1) - 1) * Math.Clamp(p.PageSize, 1, 200);
    protected static int Take(PageQuery p) => Math.Clamp(p.PageSize, 1, 200);
}

// ============================================================ 流程定義
[Authorize]
[ApiController]
[Route("wf/definition")]
public class WfDefinitionController : WorkflowControllerBase
{
    private readonly WorkflowDbContext _db;
    private readonly MarkKeDbContext _core;
    private readonly ApproverResolver _resolver;
    public WfDefinitionController(WorkflowDbContext db, MarkKeDbContext core, ApproverResolver resolver) { _db = db; _core = core; _resolver = resolver; }

    public class PreviewRequest { public JsonElement Graph { get; set; } public long InitiatorId { get; set; } public Dictionary<string, object?>? Data { get; set; } }

    /// <summary>一鍵建立簽核的預設通知範本與規則（站內信）。已存在的不動，可重複執行。</summary>
    [RequirePermission("wf:definition:edit")]
    [Log(Title = "簽核預設通知", BusinessType = BusinessType.Insert)]
    [HttpPost("default-notifications")]
    public async Task<IActionResult> DefaultNotifications([FromServices] MarkKe.Notify.NotifyDbContext notify)
    {
        var r = await MarkKe.Workflow.DefaultNotifications.EnsureAsync(notify, HttpContext.RequestAborted);
        return Ok(AjaxResult.Success("操作成功", r));
    }

    /// <summary>試算：假設由某人起單，每個簽核節點會找到誰（設計流程時確認組織設定是否正確）。</summary>
    /// <summary>檢查子流程：呼叫的流程要已發布、不能直接或繞一圈呼叫到自己、巢狀不超過上限。</summary>
    private async Task<List<string>> CheckSubProcessesAsync(string code, WfGraph graph)
    {
        var errs = new List<string>();
        async Task Visit(string current, WfGraph g, List<string> path)
        {
            foreach (var n in g.Nodes.Where(n => n.Type == WfNodeTypes.SubProcess))
            {
                var target = n.SubDefinitionCode ?? "";
                if (path.Contains(target)) { errs.Add($"子流程「{n.Name}」會繞回呼叫自己（{string.Join(" → ", path.Append(target))}）"); continue; }
                if (path.Count > WfNodeTypes.MaxSubDepth) { errs.Add($"子流程巢狀超過 {WfNodeTypes.MaxSubDepth} 層（{string.Join(" → ", path.Append(target))}）"); continue; }
                var def = await _db.Definitions.AsNoTracking().Where(x => x.Code == target && x.Status == "1").OrderByDescending(x => x.Version).FirstOrDefaultAsync();
                if (def is null) { errs.Add($"子流程「{n.Name}」呼叫的流程「{target}」不存在或尚未發布"); continue; }
                await Visit(target, WfGraph.Parse(def.GraphJson), [.. path, target]);
            }
        }
        await Visit(code, graph, [code]);
        return errs.Distinct().ToList();
    }

    [RequirePermission("wf:definition:list")]
    [HttpPost("preview-approvers")]
    public async Task<IActionResult> PreviewApprovers([FromBody] PreviewRequest req)
    {
        var graph = WfGraph.Parse(req.Graph.GetRawText());
        var user = await _core.SysUsers.AsNoTracking().FirstOrDefaultAsync(u => u.UserId == req.InitiatorId && u.DelFlag == "0") ?? throw new ServiceException("請選擇起單人");
        var inst = new WfInstance { InstanceId = 0, InitiatorId = user.UserId, InitiatorDeptId = user.DeptId, DataJson = JsonSerializer.Serialize(req.Data ?? new(), new JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }) };
        var result = new List<object>();
        foreach (var node in graph.Nodes.Where(n => n.Type == WfNodeTypes.Approval))
        {
            var r = await _resolver.ResolveAsync(node, inst);
            var names = await _core.SysUsers.AsNoTracking().Where(u => r.Users.Contains(u.UserId)).Select(u => new { u.UserId, u.NickName }).ToListAsync();
            result.Add(new { nodeId = node.Id, name = node.Name, users = names, problem = r.NoneExist ? r.Problem : null, skipped = r.OnlyInitiator });
        }
        return Ok(AjaxResult.Success("操作成功", result));
    }

    public class SaveRequest { public long? DefinitionId { get; set; } public string Code { get; set; } = ""; public string Name { get; set; } = ""; public string? Remark { get; set; } public JsonElement Graph { get; set; } }

    /// <summary>每個流程代碼只列最新的一個版本。</summary>
    [RequirePermission("wf:definition:list")]
    [HttpGet("list")]
    public async Task<IActionResult> List([FromQuery] PageQuery page, [FromQuery] string? name)
    {
        var latest = _db.Definitions.AsNoTracking().Where(d => d.Version == _db.Definitions.Where(x => x.Code == d.Code).Max(x => x.Version));
        if (!string.IsNullOrWhiteSpace(name)) latest = latest.Where(d => d.Name.Contains(name) || d.Code.Contains(name));
        var total = await latest.LongCountAsync();
        var rows = await latest.OrderBy(d => d.Code).Skip(Skip(page)).Take(Take(page)).Select(d => new { d.DefinitionId, d.Code, d.Name, d.Version, d.Status, d.Remark, d.PublishTime, d.CreateTime }).ToListAsync();
        return Page(rows, total);
    }

    [RequirePermission("wf:definition:list")]
    [HttpGet("{id:long}")]
    public async Task<IActionResult> Get(long id)
    {
        var d = await _db.Definitions.AsNoTracking().FirstOrDefaultAsync(x => x.DefinitionId == id) ?? throw new ServiceException("流程不存在");
        var versions = await _db.Definitions.AsNoTracking().Where(x => x.Code == d.Code).OrderByDescending(x => x.Version).Select(x => new { x.DefinitionId, x.Version, x.Status, x.PublishTime }).ToListAsync();
        return Ok(AjaxResult.Success("操作成功", new { d.DefinitionId, d.Code, d.Name, d.Version, d.Status, d.Remark, graph = JsonSerializer.Deserialize<JsonElement>(d.GraphJson), versions }));
    }

    /// <summary>儲存草稿：該代碼已有草稿就更新它，否則（沒有或最新版已發布）建立新版本草稿。草稿可以不完整；發布時才完整檢查。</summary>
    [RequirePermission("wf:definition:edit")]
    [Log(Title = "簽核流程", BusinessType = BusinessType.Update)]
    [HttpPost]
    public async Task<IActionResult> Save([FromBody] SaveRequest req)
    {
        var code = (req.Code ?? "").Trim(); var name = (req.Name ?? "").Trim();
        if (code.Length is 0 or > 64 || !System.Text.RegularExpressions.Regex.IsMatch(code, @"^[A-Za-z0-9_\-\.]+$")) throw new ServiceException("流程代碼必填，只能用英數字、底線、減號與句點，最長 64 字");
        if (name.Length is 0 or > 100) throw new ServiceException("流程名稱必填，最長 100 字");
        if (req.Graph.ValueKind != JsonValueKind.Object) throw new ServiceException("缺少流程圖");
        var graph = WfGraph.Parse(req.Graph.GetRawText());               // 格式不對在這裡就擋下

        var draft = await _db.Definitions.FirstOrDefaultAsync(d => d.Code == code && d.Status == "0");
        if (draft is null)
        {
            var max = await _db.Definitions.Where(d => d.Code == code).MaxAsync(d => (int?)d.Version) ?? 0;
            draft = new WfDefinition { Code = code, Version = max + 1, CreateBy = MyName };
            _db.Definitions.Add(draft);
        }
        draft.Name = name; draft.Remark = req.Remark; draft.GraphJson = graph.ToJson(); draft.UpdateTime = DateTime.UtcNow;
        await _db.SaveChangesAsync();
        return Ok(AjaxResult.Success("操作成功", new { draft.DefinitionId, draft.Version }));
    }

    /// <summary>發布草稿：完整檢查流程圖，通過後成為生效版本，舊的生效版本標為已被取代（進行中的單據不受影響）。</summary>
    [RequirePermission("wf:definition:publish")]
    [Log(Title = "簽核流程", BusinessType = BusinessType.Update)]
    [HttpPost("{id:long}/publish")]
    public async Task<IActionResult> Publish(long id)
    {
        var d = await _db.Definitions.FirstOrDefaultAsync(x => x.DefinitionId == id) ?? throw new ServiceException("流程不存在");
        if (d.Status != "0") throw new ServiceException("只有草稿可以發布");
        var parsed = WfGraph.Parse(d.GraphJson);
        var errors = parsed.Validate();
        if (errors.Count == 0) errors.AddRange(await CheckSubProcessesAsync(d.Code, parsed));
        if (errors.Count > 0) throw new ServiceException("流程圖有問題，無法發布：" + string.Join("；", errors));
        foreach (var old in await _db.Definitions.Where(x => x.Code == d.Code && x.Status == "1").ToListAsync()) old.Status = "2";
        d.Status = "1"; d.PublishTime = DateTime.UtcNow;
        await _db.SaveChangesAsync();
        return Ok(AjaxResult.Success());
    }

    [RequirePermission("wf:definition:list")]
    [HttpPost("validate")]
    public IActionResult Validate([FromBody] JsonElement graph)
        => Ok(AjaxResult.Success("操作成功", WfGraph.Parse(graph.GetRawText()).Validate()));

    /// <summary>匯出：只含流程圖與名稱，可在別的環境匯入（簽核人若是指定使用者／角色編號，要在對方環境確認）。</summary>
    [RequirePermission("wf:definition:list")]
    [HttpGet("{id:long}/export")]
    public async Task<IActionResult> Export(long id)
    {
        var d = await _db.Definitions.AsNoTracking().FirstOrDefaultAsync(x => x.DefinitionId == id) ?? throw new ServiceException("流程不存在");
        return Ok(AjaxResult.Success("操作成功", new { format = "markke-workflow/1", d.Code, d.Name, d.Remark, graph = JsonSerializer.Deserialize<JsonElement>(d.GraphJson) }));
    }

    [RequirePermission("wf:definition:remove")]
    [Log(Title = "簽核流程", BusinessType = BusinessType.Delete)]
    [HttpDelete("{id:long}")]
    public async Task<IActionResult> Remove(long id)
    {
        var d = await _db.Definitions.FirstOrDefaultAsync(x => x.DefinitionId == id) ?? throw new ServiceException("流程不存在");
        if (d.Status != "0") throw new ServiceException("只能刪除草稿；已發布的流程請發布新版本取代");
        _db.Definitions.Remove(d);
        await _db.SaveChangesAsync();
        return Ok(AjaxResult.Success());
    }
}

// ============================================================ 單據與待辦
[Authorize]
[ApiController]
[Route("wf")]
public class WfInstanceController : WorkflowControllerBase
{
    private readonly WorkflowDbContext _db;
    private readonly MarkKeDbContext _core;
    private readonly IWorkflowService _wf;
    public WfInstanceController(WorkflowDbContext db, MarkKeDbContext core, IWorkflowService wf) { _db = db; _core = core; _wf = wf; }

    public class StartBody { public string DefinitionCode { get; set; } = ""; public string Title { get; set; } = ""; public Dictionary<string, object?>? Data { get; set; } public string? BusinessKey { get; set; } }
    public class ResumeBody { public List<long>? AssignTo { get; set; } }
    public class CommentBody { public string? Comment { get; set; } }

    /// <summary>可以起單的流程（每個代碼目前已發布的版本）。</summary>
    [HttpGet("startable")]
    public async Task<IActionResult> Startable()
    {
        var rows = await _db.Definitions.AsNoTracking().Where(d => d.Status == "1").OrderBy(d => d.Name).Select(d => new { d.Code, d.Name, d.Version, d.Remark }).ToListAsync();
        return Ok(AjaxResult.Success("操作成功", rows));
    }

    /// <summary>起單（任何登入者都可以對已發布的流程起單，起單人固定是自己）。</summary>
    [Log(Title = "簽核起單", BusinessType = BusinessType.Insert)]
    [HttpPost("instance")]
    public async Task<IActionResult> Start([FromBody] StartBody body)
    {
        var inst = await _wf.StartAsync(new StartRequest { DefinitionCode = body.DefinitionCode, InitiatorId = MyUserId, Title = body.Title, Data = body.Data, BusinessKey = body.BusinessKey }, HttpContext.RequestAborted);
        return Ok(AjaxResult.Success("操作成功", new { inst.InstanceId, inst.Status }));
    }

    [HttpPost("task/{id:long}/act")]
    [Log(Title = "簽核處理", BusinessType = BusinessType.Update)]
    public async Task<IActionResult> Act(long id, [FromBody] TaskActionRequest body)
    {
        await _wf.ActAsync(id, MyUserId, body, HttpContext.RequestAborted);
        return Ok(AjaxResult.Success());
    }

    [HttpPost("instance/{id:long}/withdraw")]
    [Log(Title = "簽核撤回", BusinessType = BusinessType.Update)]
    public async Task<IActionResult> Withdraw(long id, [FromBody] CommentBody? body)
    {
        await _wf.WithdrawAsync(id, MyUserId, body?.Comment, HttpContext.RequestAborted);
        return Ok(AjaxResult.Success());
    }

    [RequirePermission("wf:instance:resume")]
    [Log(Title = "簽核恢復", BusinessType = BusinessType.Update)]
    [HttpPost("instance/{id:long}/resume")]
    public async Task<IActionResult> Resume(long id, [FromBody] ResumeBody? body)
    {
        await _wf.ResumeAsync(id, MyUserId, body?.AssignTo, HttpContext.RequestAborted);
        return Ok(AjaxResult.Success());
    }

    /// <summary>我的待辦（含被退回需重新送出的）。</summary>
    [HttpGet("todo")]
    public async Task<IActionResult> Todo([FromQuery] PageQuery page)
    {
        var me = MyUserId;
        var q = from t in _db.Tasks.AsNoTracking() join i in _db.Instances.AsNoTracking() on t.InstanceId equals i.InstanceId
                where t.AssigneeId == me && t.Status == "pending" && i.Status != "paused" orderby t.TaskId descending
                select new { t.TaskId, t.InstanceId, i.DocNo, i.Title, i.DefinitionName, t.NodeName, t.Kind, t.CreateTime, t.DueTime, i.InitiatorId, t.OriginalAssigneeId };
        var total = await q.LongCountAsync();
        var rows = await q.Skip(Skip(page)).Take(Take(page)).ToListAsync();
        var origIds = rows.Where(r => r.OriginalAssigneeId != null).Select(r => r.OriginalAssigneeId!.Value).Distinct().ToList();
        var names = await _core.SysUsers.AsNoTracking().Where(u => origIds.Contains(u.UserId)).ToDictionaryAsync(u => u.UserId, u => u.NickName);
        var list = await WithNames(rows, r => r.InitiatorId);
        foreach (var d in list.Cast<Dictionary<string, object?>>()) d["onBehalfOf"] = d["originalAssigneeId"] is long o ? names.GetValueOrDefault(o, "#" + o) : null;
        return Page(list, total);
    }

    /// <summary>我已辦的。</summary>
    [HttpGet("done")]
    public async Task<IActionResult> Done([FromQuery] PageQuery page)
    {
        var me = MyUserId;
        var q = from t in _db.Tasks.AsNoTracking() join i in _db.Instances.AsNoTracking() on t.InstanceId equals i.InstanceId
                where t.AssigneeId == me && t.Status != "pending" && t.Status != "waiting" && t.Status != "cancelled" orderby t.TaskId descending
                select new { t.TaskId, t.InstanceId, i.DocNo, i.Title, i.DefinitionName, t.NodeName, t.Action, t.Comment, t.FinishTime, InstanceStatus = i.Status, i.InitiatorId };
        var total = await q.LongCountAsync();
        return Page(await WithNames(await q.Skip(Skip(page)).Take(Take(page)).ToListAsync(), r => r.InitiatorId), total);
    }

    /// <summary>我發起的。</summary>
    [HttpGet("instance/mine")]
    public async Task<IActionResult> Mine([FromQuery] PageQuery page, [FromQuery] string? status)
    {
        var me = MyUserId;
        var q = _db.Instances.AsNoTracking().Where(i => i.InitiatorId == me);
        if (!string.IsNullOrWhiteSpace(status)) q = q.Where(i => i.Status == status);
        var total = await q.LongCountAsync();
        return Page(await q.OrderByDescending(i => i.InstanceId).Skip(Skip(page)).Take(Take(page)).Select(i => new { i.InstanceId, i.DocNo, i.Title, i.DefinitionName, i.Status, i.PauseReason, i.StartTime, i.EndTime }).ToListAsync(), total);
    }

    /// <summary>管理員看全部單據。</summary>
    [RequirePermission("wf:instance:list")]
    [HttpGet("instance/list")]
    public async Task<IActionResult> All([FromQuery] PageQuery page, [FromQuery] string? status, [FromQuery] string? keyword)
    {
        var q = _db.Instances.AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(status)) q = q.Where(i => i.Status == status);
        if (!string.IsNullOrWhiteSpace(keyword)) q = q.Where(i => i.Title.Contains(keyword) || i.BusinessKey == keyword);
        var total = await q.LongCountAsync();
        var rows = await q.OrderByDescending(i => i.InstanceId).Skip(Skip(page)).Take(Take(page)).Select(i => new { i.InstanceId, i.DocNo, i.Title, i.DefinitionName, i.Status, i.PauseReason, i.InitiatorId, i.StartTime, i.EndTime }).ToListAsync();
        return Page(await WithNames(rows, r => r.InitiatorId), total);
    }

    public class ReassignBody { public long FromUserId { get; set; } public long ToUserId { get; set; } public string? Comment { get; set; } }

    /// <summary>組織異動／離職：把某人所有待辦改交給另一人。</summary>
    [RequirePermission("wf:task:reassign")]
    [Log(Title = "待辦重新指派", BusinessType = BusinessType.Update)]
    [HttpPost("task/reassign")]
    public async Task<IActionResult> Reassign([FromBody] ReassignBody body)
    {
        var (moved, skipped) = await _wf.ReassignAsync(body.FromUserId, body.ToUserId, MyUserId, body.Comment, HttpContext.RequestAborted);
        return Ok(AjaxResult.Success($"已改交 {moved} 筆待辦" + (skipped > 0 ? $"，{skipped} 筆因對方在同一關已有待辦而略過" : ""), new { moved, skipped }));
    }

    /// <summary>某人目前待辦的數量（重新指派前先看）。</summary>
    [RequirePermission("wf:task:reassign")]
    [HttpGet("task/count/{userId:long}")]
    public async Task<IActionResult> OpenCount(long userId)
        => Ok(AjaxResult.Success("操作成功", await _db.Tasks.CountAsync(t => t.AssigneeId == userId && (t.Status == "pending" || t.Status == "waiting"))));

    // ---- 意見片語與簽名（每個人管理自己的）
    [HttpGet("phrase/mine")]
    public async Task<IActionResult> MyPhrases() { var me = MyUserId; return Ok(AjaxResult.Success("操作成功", await _db.Phrases.AsNoTracking().Where(p => p.UserId == me).OrderBy(p => p.SortNo).ThenBy(p => p.PhraseId).Select(p => p.Text).ToListAsync())); }

    public class PhrasesBody { public List<string> Phrases { get; set; } = new(); }
    [HttpPut("phrase/mine")]
    public async Task<IActionResult> SavePhrases([FromBody] PhrasesBody b)
    {
        var me = MyUserId;
        var list = b.Phrases.Select(x => (x ?? "").Trim()).Where(x => x.Length > 0).Distinct().ToList();
        if (list.Count > 30) throw new ServiceException("最多 30 句");
        if (list.Any(x => x.Length > 200)) throw new ServiceException("每句最長 200 字");
        _db.Phrases.RemoveRange(await _db.Phrases.Where(p => p.UserId == me).ToListAsync());
        for (var i = 0; i < list.Count; i++) _db.Phrases.Add(new WfPhrase { UserId = me, Text = list[i], SortNo = i });
        await _db.SaveChangesAsync();
        return Ok(AjaxResult.Success());
    }

    [HttpGet("signature/mine")]
    public async Task<IActionResult> MySignature() { var me = MyUserId; return Ok(AjaxResult.Success("操作成功", await _db.Signatures.AsNoTracking().Where(s => s.UserId == me).Select(s => s.ImageData).FirstOrDefaultAsync())); }

    public class SignatureBody { public string? Image { get; set; } }
    [HttpPut("signature/mine")]
    public async Task<IActionResult> SaveSignature([FromBody] SignatureBody b)
    {
        var me = MyUserId;
        var row = await _db.Signatures.FirstOrDefaultAsync(s => s.UserId == me);
        if (string.IsNullOrWhiteSpace(b.Image)) { if (row is not null) _db.Signatures.Remove(row); await _db.SaveChangesAsync(); return Ok(AjaxResult.Success()); }
        if (!(b.Image.StartsWith("data:image/png;base64,") || b.Image.StartsWith("data:image/jpeg;base64,"))) throw new ServiceException("簽名圖片只能是 PNG 或 JPEG");
        if (b.Image.Length > 280_000) throw new ServiceException("簽名圖片太大，請縮小到 200 KB 以內");
        try { Convert.FromBase64String(b.Image[(b.Image.IndexOf(',') + 1)..]); } catch (FormatException) { throw new ServiceException("簽名圖片資料不正確"); }
        if (row is null) _db.Signatures.Add(new WfSignature { UserId = me, ImageData = b.Image }); else row.ImageData = b.Image;
        await _db.SaveChangesAsync();
        return Ok(AjaxResult.Success());
    }

    // ---- 簽核報表
    /// <summary>期間內（依起單時間）的單據統計：各流程件數與平均簽核時數、各關卡平均處理時數與逾時率、目前卡最久的待辦。</summary>
    [RequirePermission("wf:report:list")]
    [HttpGet("report")]
    public async Task<IActionResult> Report([FromQuery] DateTime? from, [FromQuery] DateTime? to, [FromQuery] string? code)
    {
        var start = (from ?? DateTime.UtcNow.AddDays(-30)).ToUniversalTime(); var end = (to ?? DateTime.UtcNow.AddDays(1)).ToUniversalTime();
        var iq = _db.Instances.AsNoTracking().Where(i => i.StartTime >= start && i.StartTime < end);
        if (!string.IsNullOrWhiteSpace(code)) iq = iq.Where(i => i.DefinitionCode == code);
        var insts = await iq.Take(50000).Select(i => new { i.InstanceId, i.DefinitionCode, i.DefinitionName, i.Status, i.StartTime, i.EndTime }).ToListAsync();
        var ids = insts.Select(i => i.InstanceId).ToList();
        var tasks = ids.Count == 0 ? [] : await _db.Tasks.AsNoTracking().Where(t => ids.Contains(t.InstanceId) && t.Kind != "resubmit" && t.Status != "cancelled" && t.Status != "waiting").Select(t => new { t.TaskId, t.InstanceId, t.NodeName, t.AssigneeId, t.Status, t.CreateTime, t.FinishTime, t.DueTime }).ToListAsync();
        var now = DateTime.UtcNow;
        double Hours(DateTime? a, DateTime? b) => a is null || b is null ? 0 : Math.Max(0, (b.Value - a.Value).TotalHours);

        var byFlow = insts.GroupBy(i => new { i.DefinitionCode, i.DefinitionName }).Select(g => new
        {
            code = g.Key.DefinitionCode, name = g.Key.DefinitionName, total = g.Count(),
            approved = g.Count(i => i.Status == "approved"), rejected = g.Count(i => i.Status == "rejected"), running = g.Count(i => i.Status is "running" or "paused" or "returned"), withdrawn = g.Count(i => i.Status == "withdrawn"),
            avgHours = Math.Round(g.Where(i => i.Status == "approved" && i.EndTime != null).Select(i => Hours(i.StartTime, i.EndTime)).DefaultIfEmpty(0).Average(), 1)
        }).OrderByDescending(x => x.total).ToList();

        var defOf = insts.ToDictionary(i => i.InstanceId, i => i.DefinitionName);
        var byNode = tasks.GroupBy(t => new { Flow = defOf[t.InstanceId], t.NodeName }).Select(g =>
        {
            var done = g.Where(t => t.Status != "pending").ToList();
            var withDue = g.Where(t => t.DueTime != null).ToList();
            var overdue = withDue.Count(t => (t.FinishTime ?? now) > t.DueTime);
            return new
            {
                flow = g.Key.Flow, node = g.Key.NodeName, tasks = g.Count(), pending = g.Count(t => t.Status == "pending"),
                avgHours = Math.Round(done.Select(t => Hours(t.CreateTime, t.FinishTime)).DefaultIfEmpty(0).Average(), 1),
                overdueRate = withDue.Count == 0 ? (double?)null : Math.Round(overdue * 100.0 / withDue.Count, 1)
            };
        }).OrderByDescending(x => x.avgHours).ToList();

        var stuck = tasks.Where(t => t.Status == "pending").OrderBy(t => t.CreateTime).Take(10).ToList();
        var titles = await _db.Instances.AsNoTracking().Where(i => stuck.Select(s => s.InstanceId).Contains(i.InstanceId)).ToDictionaryAsync(i => i.InstanceId, i => new { i.Title, i.DocNo });
        var uids = stuck.Select(s => s.AssigneeId).Distinct().ToList();
        var names = await _core.SysUsers.AsNoTracking().Where(u => uids.Contains(u.UserId)).ToDictionaryAsync(u => u.UserId, u => u.NickName);
        var stuckRows = stuck.Select(s => new { s.InstanceId, docNo = titles[s.InstanceId].DocNo, title = titles[s.InstanceId].Title, node = s.NodeName, assignee = names.GetValueOrDefault(s.AssigneeId, ""), waitingHours = Math.Round(Hours(s.CreateTime, now), 1) }).ToList();

        // 處理人排行：已處理件數與平均處理時數
        var byUserRaw = tasks.Where(t => t.Status != "pending").GroupBy(t => t.AssigneeId).Select(g => new { userId = g.Key, count = g.Count(), avgHours = Math.Round(g.Select(t => Hours(t.CreateTime, t.FinishTime)).Average(), 1) }).OrderByDescending(x => x.count).Take(10).ToList();
        var uids2 = byUserRaw.Select(x => x.userId).ToList();
        var names2 = await _core.SysUsers.AsNoTracking().Where(u => uids2.Contains(u.UserId)).ToDictionaryAsync(u => u.UserId, u => u.NickName);
        var byUser = byUserRaw.Select(x => new { user = names2.GetValueOrDefault(x.userId, ""), x.count, x.avgHours }).ToList();

        return Ok(AjaxResult.Success("操作成功", new { total = insts.Count, byFlow, byNode, stuck = stuckRows, byUser }));
    }

    // ---- 代理人設定（每個人管理自己的）
    public class DelegationBody { public long? DelegationId { get; set; } public long DelegateId { get; set; } public DateTime StartTime { get; set; } public DateTime EndTime { get; set; } public string? DefinitionCode { get; set; } public bool Enabled { get; set; } = true; public string? Remark { get; set; } }

    [HttpGet("delegation/mine")]
    public async Task<IActionResult> MyDelegations()
    {
        var me = MyUserId;
        var rows = await _db.Delegations.AsNoTracking().Where(d => d.UserId == me).OrderByDescending(d => d.DelegationId).ToListAsync();
        var ids = rows.Select(r => r.DelegateId).Distinct().ToList();
        var names = await _core.SysUsers.AsNoTracking().Where(u => ids.Contains(u.UserId)).ToDictionaryAsync(u => u.UserId, u => u.NickName);
        return Ok(AjaxResult.Success("操作成功", rows.Select(r => new { r.DelegationId, r.DelegateId, delegateName = names.GetValueOrDefault(r.DelegateId, ""), r.StartTime, r.EndTime, r.DefinitionCode, r.Enabled, r.Remark })));
    }

    [HttpPost("delegation")]
    [Log(Title = "代理人設定", BusinessType = BusinessType.Update)]
    public async Task<IActionResult> SaveDelegation([FromBody] DelegationBody b)
    {
        var me = MyUserId;
        if (b.DelegateId == me) throw new ServiceException("不能指定自己當代理人");
        if (b.EndTime <= b.StartTime) throw new ServiceException("結束時間要晚於開始時間");
        if (!await _core.SysUsers.AnyAsync(u => u.UserId == b.DelegateId && u.Status == MarkKe.Common.Constants.MarkKeConstants.Normal && u.DelFlag == MarkKe.Common.Constants.MarkKeConstants.DelFlagExist)) throw new ServiceException("代理人不存在或已停用");
        var code = string.IsNullOrWhiteSpace(b.DefinitionCode) ? null : b.DefinitionCode.Trim();
        WfDelegation d;
        if (b.DelegationId is { } id) d = await _db.Delegations.FirstOrDefaultAsync(x => x.DelegationId == id && x.UserId == me) ?? throw new ServiceException("設定不存在");
        else { d = new WfDelegation { UserId = me }; _db.Delegations.Add(d); }
        d.DelegateId = b.DelegateId; d.StartTime = b.StartTime.ToUniversalTime(); d.EndTime = b.EndTime.ToUniversalTime(); d.DefinitionCode = code; d.Enabled = b.Enabled; d.Remark = b.Remark;
        await _db.SaveChangesAsync();
        return Ok(AjaxResult.Success());
    }

    [HttpDelete("delegation/{id:long}")]
    public async Task<IActionResult> DeleteDelegation(long id)
    {
        var me = MyUserId;
        var d = await _db.Delegations.FirstOrDefaultAsync(x => x.DelegationId == id && x.UserId == me) ?? throw new ServiceException("設定不存在");
        _db.Delegations.Remove(d);
        await _db.SaveChangesAsync();
        return Ok(AjaxResult.Success());
    }

    /// <summary>單據明細：基本資料、待辦與簽核紀錄。只有相關的人（起單人、曾被指派的人）或有查詢權限的人看得到。</summary>
    [HttpGet("instance/{id:long}")]
    public async Task<IActionResult> Detail(long id)
    {
        var i = await _db.Instances.AsNoTracking().FirstOrDefaultAsync(x => x.InstanceId == id) ?? throw new ServiceException("單據不存在");
        var me = MyUserId;
        var tasks = await _db.Tasks.AsNoTracking().Where(t => t.InstanceId == id).OrderBy(t => t.TaskId).ToListAsync();
        if (i.InitiatorId != me && !tasks.Any(t => t.AssigneeId == me) && !Has("wf:instance:query")) throw new ServiceException("沒有權限查看這張單");
        var logs = await _db.Logs.AsNoTracking().Where(l => l.InstanceId == id).OrderBy(l => l.LogId).ToListAsync();
        var ids = tasks.Select(t => t.AssigneeId).Concat(logs.Where(l => l.UserId != null).Select(l => l.UserId!.Value)).Append(i.InitiatorId).Distinct().ToList();
        var names = await _core.SysUsers.AsNoTracking().Where(u => ids.Contains(u.UserId)).ToDictionaryAsync(u => u.UserId, u => u.NickName);
        string N(long? u) => u is { } v ? names.GetValueOrDefault(v, "#" + v) : "系統";
        var filteredData = JsonSerializer.Deserialize<Dictionary<string, object?>>(i.DataJson) ?? new();
        foreach (var f in HttpContext.RequestServices.GetServices<IWorkflowDataFilter>()) filteredData = await f.FilterAsync(i, me, filteredData, HttpContext.RequestAborted);
        return Ok(AjaxResult.Success("操作成功", new
        {
            i.InstanceId, i.DocNo, i.Title, i.DefinitionCode, i.DefinitionName, i.Version, i.BusinessKey, i.Status, i.PauseReason, i.StartTime, i.EndTime, i.InitiatorId, initiator = N(i.InitiatorId),
            data = filteredData,
            parent = i.ParentInstanceId is { } pid ? await _db.Instances.AsNoTracking().Where(x => x.InstanceId == pid).Select(x => new { x.InstanceId, x.Title, x.Status }).FirstOrDefaultAsync() : null,
            children = await _db.Instances.AsNoTracking().Where(x => x.ParentInstanceId == id).OrderBy(x => x.InstanceId).Select(x => new { x.InstanceId, x.Title, x.Status, x.DefinitionName }).ToListAsync(),
            signatures = await _db.Signatures.AsNoTracking().Where(s => ids.Contains(s.UserId)).ToDictionaryAsync(s => s.UserId, s => s.ImageData),
            tasks = tasks.Select(t => new { t.TaskId, t.NodeId, t.NodeName, t.AssigneeId, assignee = N(t.AssigneeId), onBehalfOf = t.OriginalAssigneeId is { } o ? N(o) : null, t.Kind, t.Status, t.Action, t.Comment, t.CreateTime, t.DueTime, t.FinishTime }),
            logs = logs.Select(l => new { l.LogId, l.NodeName, l.UserId, user = N(l.UserId), l.Action, l.Comment, l.CreateTime })
        }));
    }

    private async Task<List<object>> WithNames<T>(List<T> rows, Func<T, long> initiator)
    {
        var ids = rows.Select(initiator).Distinct().ToList();
        var names = await _core.SysUsers.AsNoTracking().Where(u => ids.Contains(u.UserId)).ToDictionaryAsync(u => u.UserId, u => u.NickName);
        return rows.Select(r => (object)new Dictionary<string, object?>(ToDict(r)) { ["initiator"] = names.GetValueOrDefault(initiator(r), "") }).ToList();
    }

    private static Dictionary<string, object?> ToDict<T>(T row)
        => typeof(T).GetProperties().ToDictionary(p => char.ToLowerInvariant(p.Name[0]) + p.Name[1..], p => p.GetValue(row));
}
