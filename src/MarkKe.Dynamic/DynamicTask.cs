using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MarkKe.Common.Exceptions;
using MarkKe.Framework.Security;
using MarkKe.Workflow;

namespace MarkKe.Dynamic;

public sealed record DetailPermView(bool CanAdd, bool CanDelete);

/// <summary>簽核人在某個關卡看到（與可編輯）的表單：隱藏的欄位已拿掉，並帶著每個欄位的權限。</summary>
public sealed class TaskFormView
{
    public long? TaskId { get; init; }
    public string? NodeName { get; init; }
    public string Code { get; init; } = "";
    public long RowId { get; init; }
    public FormDef Form { get; init; } = new();
    public List<FormDef> Details { get; init; } = new();
    public Dictionary<string, object?> Row { get; init; } = new();
    /// <summary>欄位名（明細欄位為「明細代碼.欄位名」）→ hidden／readonly／edit／required。</summary>
    public Dictionary<string, string> Perms { get; init; } = new();
    public Dictionary<string, DetailPermView> DetailPerms { get; init; } = new();
    public bool Editable { get; init; }
}

public partial class DynamicService
{
    private WorkflowDbContext Wf => _sp.GetRequiredService<WorkflowDbContext>();

    private sealed record TaskCtx(WfTask Task, WfInstance Inst, WfNode? Node, string Code, long RowId, Published Form);

    private static bool TryParseKey(string? key, out string code, out long id)
    {
        code = ""; id = 0;
        if (key is null || !key.StartsWith(BusinessPrefix)) return false;
        var p = key[BusinessPrefix.Length..].Split(':');
        if (p.Length != 2 || !long.TryParse(p[1], out id)) return false;
        code = p[0]; return true;
    }

    private async Task<WfGraph> GraphOf(WfInstance inst, CancellationToken ct)
        => WfGraph.Parse((await Wf.Definitions.AsNoTracking().FirstAsync(d => d.DefinitionId == inst.DefinitionId, ct)).GraphJson);

    private async Task<TaskCtx> ResolveTaskAsync(long taskId, long userId, CancellationToken ct)
    {
        var task = await Wf.Tasks.AsNoTracking().FirstOrDefaultAsync(t => t.TaskId == taskId, ct) ?? throw new ServiceException("待辦不存在");
        if (task.AssigneeId != userId) throw new ServiceException("這不是你的待辦");
        if (task.Status != "pending") throw new ServiceException("這筆待辦已處理或尚未輪到你");
        var inst = await Wf.Instances.AsNoTracking().FirstAsync(i => i.InstanceId == task.InstanceId, ct);
        if (!TryParseKey(inst.BusinessKey, out var code, out var rowId)) throw new ServiceException("這張單不是自訂表單送出的");
        var node = (await GraphOf(inst, ct)).Node(task.NodeId);
        return new(task, inst, node, code, rowId, await GetAsync(code, ct));
    }

    private static Dictionary<string, string> PermMap(Published p, List<FormDef> details, WfNode? node, bool allReadOnly)
    {
        var map = new Dictionary<string, string>();
        string Mode(string key) => allReadOnly ? WfFieldModes.ReadOnly : node?.FieldPerms.FirstOrDefault(x => string.Equals(x.Form, p.Def.Code, StringComparison.OrdinalIgnoreCase) && x.Field == key)?.Mode ?? WfFieldModes.ReadOnly;
        foreach (var f in p.Def.Fields) map[f.Name] = Mode(f.Name);
        foreach (var d in details) foreach (var f in d.Fields) map[d.Code + "." + f.Name] = Mode(d.Code + "." + f.Name);
        return map;
    }

    private static Dictionary<string, DetailPermView> DetailPermMap(Published p, List<FormDef> details, WfNode? node, bool none)
        => details.ToDictionary(d => d.Code, d =>
        {
            var dp = node?.DetailPerms.FirstOrDefault(x => string.Equals(x.Form, p.Def.Code, StringComparison.OrdinalIgnoreCase) && x.Detail == d.Code);
            return none || dp is null ? new DetailPermView(false, false) : new DetailPermView(dp.CanAdd, dp.CanDelete);
        });

    private async Task<TaskFormView> BuildViewAsync(Published p, long rowId, WfNode? node, WfTask? task, HashSet<string>? extraHidden, bool allReadOnly, CancellationToken ct)
    {
        var row = await _store.GetAsync(p.Def, p.Table, rowId, ct) ?? throw new ServiceException("資料不存在");
        await LabelAsync(p.Def, [row], ct);
        await AttachFilesAsync(p.Def, [row], ct);
        var details = await DetailDefsAsync(p.Def.Code, ct);
        var detailRows = new Dictionary<string, object?>();
        foreach (var d in await DetailFormsAsync(p.Def.Code, ct)) { var lines = await _store.ByMasterAsync(d.Def, d.Table, rowId, ct); await LabelAsync(d.Def, lines, ct); detailRows[d.Def.Code] = lines; }
        var perms = PermMap(p, details, node, allReadOnly);
        if (extraHidden is not null) foreach (var h in extraHidden) if (perms.ContainsKey(h)) perms[h] = WfFieldModes.Hidden;
        foreach (var f in p.Def.Fields.Where(f => perms[f.Name] == WfFieldModes.Hidden)) { row.Remove(f.Name); row.Remove(f.Name + LabelSuffix); row.Remove(f.Name + FilesSuffix); }
        foreach (var d in details)
            if (detailRows.TryGetValue(d.Code, out var o) && o is List<Dictionary<string, object?>> lines)
                foreach (var f in d.Fields.Where(f => perms[d.Code + "." + f.Name] == WfFieldModes.Hidden)) foreach (var l in lines) { l.Remove(f.Name); l.Remove(f.Name + LabelSuffix); }
        row["details"] = detailRows;
        var editable = !allReadOnly && perms.Values.Any(m => m is WfFieldModes.Edit or WfFieldModes.Required) || DetailPermMap(p, details, node, allReadOnly).Values.Any(x => x.CanAdd || x.CanDelete);
        return new TaskFormView { TaskId = task?.TaskId, NodeName = task?.NodeName, Code = p.Def.Code, RowId = rowId, Form = p.Def, Details = details, Row = row, Perms = perms, DetailPerms = DetailPermMap(p, details, node, allReadOnly), Editable = editable };
    }

    /// <summary>這個人在這張單上曾被指派過的所有關卡，其「隱藏」欄位的聯集（簽核人不能從別的地方看到）。</summary>
    private async Task<HashSet<string>> HiddenForViewerAsync(WfInstance inst, Published p, long viewerId, CancellationToken ct)
    {
        var hidden = new HashSet<string>();
        var nodeIds = await Wf.Tasks.AsNoTracking().Where(t => t.InstanceId == inst.InstanceId && t.AssigneeId == viewerId).Select(t => t.NodeId).Distinct().ToListAsync(ct);
        if (nodeIds.Count == 0) return hidden;
        var graph = await GraphOf(inst, ct);
        foreach (var id in nodeIds)
            foreach (var fp in graph.Node(id)?.FieldPerms ?? new()) if (fp.Mode == WfFieldModes.Hidden && string.Equals(fp.Form, p.Def.Code, StringComparison.OrdinalIgnoreCase)) hidden.Add(fp.Field);
        return hidden;
    }

    /// <summary>單據明細裡的表單面板：有待辦就依關卡權限（可編輯），否則唯讀（仍套用隱藏）。</summary>
    public async Task<TaskFormView?> InstanceFormAsync(long instanceId, long viewerId, CancellationToken ct = default)
    {
        var inst = await Wf.Instances.AsNoTracking().FirstOrDefaultAsync(i => i.InstanceId == instanceId, ct) ?? throw new ServiceException("單據不存在");
        if (!TryParseKey(inst.BusinessKey, out var code, out var rowId)) return null;
        var p = await GetAsync(code, ct);
        var pending = await Wf.Tasks.AsNoTracking().Where(t => t.InstanceId == instanceId && t.AssigneeId == viewerId && t.Status == "pending").OrderBy(t => t.TaskId).FirstOrDefaultAsync(ct);
        var hidden = await HiddenForViewerAsync(inst, p, viewerId, ct);
        if (pending is not null && inst.Status == WfInstanceStatus.Running)
        {
            var node = (await GraphOf(inst, ct)).Node(pending.NodeId);
            return await BuildViewAsync(p, rowId, node, pending, hidden, false, ct);
        }
        return await BuildViewAsync(p, rowId, null, null, hidden, true, ct);
    }

    // ------------------------------------------------------------ 簽核關卡中修改
    private static string Norm(object? v) => v switch
    {
        null => "",
        DateTime d => d.TimeOfDay == TimeSpan.Zero ? d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : d.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
        bool b => b ? "true" : "false",
        decimal m => m.ToString("0.############################", CultureInfo.InvariantCulture),
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        _ => Convert.ToString(v, CultureInfo.InvariantCulture) ?? ""
    };
    private static string Cut(string s) => s.Length > 2000 ? s[..2000] : s;

    private void Log(string code, long rowId, string source, LoginUser? user, WfTask? task, WfInstance? inst, string field, string? label, object? oldV, object? newV)
    {
        var o = Norm(oldV); var n = Norm(newV);
        if (o == n) return;
        _db.ChangeLogs.Add(new DynChangeLog { FormCode = code, RowId = rowId, Source = source, InstanceId = inst?.InstanceId, TaskId = task?.TaskId, NodeName = task?.NodeName, UserId = user?.UserId, UserName = user?.User.UserName,
            Field = field, FieldLabel = label, OldValue = o == "" ? null : Cut(o), NewValue = n == "" ? null : Cut(n) });
    }

    /// <summary>簽核人在目前關卡修改表單。只能改這一關開放（可編輯、必填）的欄位；明細列的新增、刪除看關卡設定。每個變動都留紀錄，並同步更新簽核單的表單資料（條件分支才不會用到舊值）。</summary>
    public async Task SaveTaskAsync(long taskId, JsonElement body, LoginUser user, CancellationToken ct = default)
    {
        var c = await ResolveTaskAsync(taskId, user.UserId, ct);
        var p = c.Form;
        var detailForms = await DetailFormsAsync(p.Def.Code, ct);
        var details = detailForms.Select(d => d.Def).ToList();
        var perms = PermMap(p, details, c.Node, false);
        var dperms = DetailPermMap(p, details, c.Node, false);
        bool CanEdit(string key) => perms.TryGetValue(key, out var m) && m is WfFieldModes.Edit or WfFieldModes.Required;

        var old = await _store.GetAsync(p.Def, p.Table, c.RowId, ct) ?? throw new ServiceException("資料不存在");
        var values = new Dictionary<string, object?>();
        foreach (var f in p.Def.Fields.Where(f => f.Type != FieldTypes.Serial && CanEdit(f.Name)))
            if (TryGet(body, f.Name, out var raw)) values[f.Name] = Values.Coerce(RelaxRequired(f), raw);
        var row = new Dictionary<string, object?>(old);
        foreach (var kv in values) row[kv.Key] = kv.Value;
        var snapshot = new Dictionary<string, object?>(row);

        var ctx = new DynamicContext { Form = p.Def, Table = p.Table, Row = row, Old = old, Id = c.RowId, User = user, Services = _sp };
        foreach (var h in HooksOf(p.Def.Code)) await h.BeforeSaveAsync(ctx, ct);
        await RuleRunner.RunAsync(p.Def, "beforeSave", row, _sp, null, ct);
        foreach (var kv in row)
            if (p.Def.Field(kv.Key) is { } fd && (!snapshot.TryGetValue(kv.Key, out var before) || !Equals(before, kv.Value))) values[kv.Key] = Values.Coerce(RelaxRequired(fd), kv.Value);
        foreach (var f in p.Def.Fields.Where(f => f.Unique))
            if (values.TryGetValue(f.Name, out var uv) && uv is not null && await _store.ExistsAsync(p.Table, f.Name, uv, c.RowId, ct)) throw new ServiceException($"「{f.Label}」已經有相同的資料");
        await CheckRefsAsync(p.Def, values, ct);
        var fileOps = await PrepareFilesAsync(p.Def, values, old, c.RowId, ct);

        var now = DateTime.UtcNow;
        values[SystemColumns.UpdateBy] = user.User.UserName; values[SystemColumns.UpdateTime] = now;

        await using var tx = await _store.BeginAsync(ct);
        await _store.UpdateAsync(p.Table, c.RowId, values, ct);
        foreach (var f in p.Def.Fields) if (values.ContainsKey(f.Name)) Log(p.Def.Code, c.RowId, "task", user, c.Task, c.Inst, f.Name, f.Label, old.GetValueOrDefault(f.Name), values[f.Name]);

        // 明細
        if (body.ValueKind == JsonValueKind.Object && body.TryGetProperty("details", out var dj) && dj.ValueKind == JsonValueKind.Object)
            foreach (var d in detailForms)
            {
                if (!dj.TryGetProperty(d.Def.Code, out var arr) || arr.ValueKind != JsonValueKind.Array) continue;
                var perm = dperms[d.Def.Code];
                var existing = (await _store.ByMasterAsync(d.Def, d.Table, c.RowId, ct)).ToDictionary(r => Convert.ToInt64(r[SystemColumns.Id]));
                var seen = new HashSet<long>();
                foreach (var item in arr.EnumerateArray())
                {
                    long? lid = TryGet(item, "id", out var idEl) && Values.Plain(idEl) is { } idv && long.TryParse(Convert.ToString(idv, CultureInfo.InvariantCulture), out var parsed) ? parsed : null;
                    var edits = new Dictionary<string, object?>();
                    foreach (var f in d.Def.Fields.Where(f => CanEdit(d.Def.Code + "." + f.Name)))
                        if (TryGet(item, f.Name, out var raw)) edits[f.Name] = Values.Coerce(RelaxRequired(f), raw);
                    if (lid is { } id && existing.TryGetValue(id, out var cur))
                    {
                        seen.Add(id);
                        if (edits.Count == 0) continue;
                        await CheckRefsAsync(d.Def, edits, ct);
                        edits[SystemColumns.UpdateBy] = user.User.UserName; edits[SystemColumns.UpdateTime] = now;
                        await _store.UpdateAsync(d.Table, id, edits, ct);
                        foreach (var f in d.Def.Fields) if (edits.ContainsKey(f.Name)) Log(p.Def.Code, c.RowId, "task", user, c.Task, c.Inst, $"{d.Def.Code}#{id}.{f.Name}", $"{d.Def.Name}・{f.Label}", cur.GetValueOrDefault(f.Name), edits[f.Name]);
                    }
                    else
                    {
                        if (!perm.CanAdd) throw new ServiceException($"目前關卡不能新增「{d.Def.Name}」的列");
                        var line = new Dictionary<string, object?>();
                        foreach (var f in d.Def.Fields)
                            line[f.Name] = edits.TryGetValue(f.Name, out var ev) ? ev : f.Default is not null ? Values.Coerce(RelaxRequired(f), f.Default) : null;
                        await CheckRefsAsync(d.Def, line, ct);
                        line[SystemColumns.MasterId] = c.RowId; line[SystemColumns.CreateBy] = user.User.UserName; line[SystemColumns.CreateTime] = now; line[SystemColumns.UpdateBy] = user.User.UserName; line[SystemColumns.UpdateTime] = now;
                        var nid = await _store.InsertAsync(d.Table, line, ct);
                        Log(p.Def.Code, c.RowId, "task", user, c.Task, c.Inst, $"{d.Def.Code}#{nid}", d.Def.Name, null, "新增一列");
                    }
                }
                var gone = existing.Keys.Where(k => !seen.Contains(k)).ToList();
                if (gone.Count > 0)
                {
                    if (!perm.CanDelete) throw new ServiceException($"目前關卡不能刪除「{d.Def.Name}」的列");
                    await _store.DeleteAsync(d.Table, gone, ct);
                    foreach (var g in gone) Log(p.Def.Code, c.RowId, "task", user, c.Task, c.Inst, $"{d.Def.Code}#{g}", d.Def.Name, "一列", null);
                }
            }

        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        // 同步簽核單的表單資料
        var track = await Wf.Instances.FirstAsync(i => i.InstanceId == c.Inst.InstanceId, ct);
        var data = JsonSerializer.Deserialize<Dictionary<string, object?>>(track.DataJson) ?? new();
        foreach (var kv in values) if (p.Def.Field(kv.Key) is not null) data[kv.Key] = kv.Value;
        track.DataJson = JsonSerializer.Serialize(data, new JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
        await Wf.SaveChangesAsync(ct);

        await ApplyFilesAsync(p.Def, fileOps, c.RowId, ct);
        var saved = await _store.GetAsync(p.Def, p.Table, c.RowId, ct) ?? new();
        var after = new DynamicContext { Form = p.Def, Table = p.Table, Row = saved, Old = old, Id = c.RowId, User = user, Services = _sp };
        foreach (var h in HooksOf(p.Def.Code)) await h.AfterSaveAsync(after, ct);
    }

    /// <summary>同意前檢查：這一關「必填」的欄位（含明細每一列）都有填。</summary>
    public async Task CheckRequiredAsync(WfInstance inst, WfNode? node, CancellationToken ct = default)
    {
        if (node is null || !TryParseKey(inst.BusinessKey, out var code, out var rowId)) return;
        var req = node.FieldPerms.Where(x => x.Mode == WfFieldModes.Required && string.Equals(x.Form, code, StringComparison.OrdinalIgnoreCase)).ToList();
        if (req.Count == 0) return;
        var p = await GetAsync(code, ct);
        var row = await _store.GetAsync(p.Def, p.Table, rowId, ct) ?? throw new ServiceException("資料不存在");
        var forms = await DetailFormsAsync(code, ct);
        foreach (var r in req)
        {
            var dot = r.Field.IndexOf('.');
            if (dot < 0) { if (p.Def.Field(r.Field) is { } f && Empty(row.GetValueOrDefault(r.Field))) throw new ServiceException($"請先填寫「{f.Label}」"); continue; }
            var d = forms.FirstOrDefault(x => x.Def.Code == r.Field[..dot]); var df = d?.Def.Field(r.Field[(dot + 1)..]);
            if (d is null || df is null) continue;
            foreach (var line in await _store.ByMasterAsync(d.Def, d.Table, rowId, ct))
                if (Empty(line.GetValueOrDefault(df.Name))) throw new ServiceException($"請先填寫「{d.Def.Name}・{df.Label}」（每一列都要填）");
        }
    }
    private static bool Empty(object? v) => v is null || (v is string s && s.Trim().Length == 0);

    // ------------------------------------------------------------ 修改紀錄查詢
    public async Task<List<DynChangeLog>> ChangesAsync(string code, long rowId, CancellationToken ct = default)
        => await _db.ChangeLogs.AsNoTracking().Where(l => l.FormCode == code && l.RowId == rowId).OrderBy(l => l.LogId).ToListAsync(ct);

    /// <summary>設計流程用：目前綁定這個流程代碼的已發布表單（含明細表）與其欄位。</summary>
    public async Task<List<object>> FormsForWorkflowAsync(string workflowCode, CancellationToken ct = default)
    {
        var res = new List<object>();
        var rows = await _db.Forms.AsNoTracking().Where(f => f.Status == "1" && f.PublishedJson != null && f.Kind != "detail").ToListAsync(ct);
        foreach (var f in rows)
        {
            var def = FormDef.Parse(f.PublishedJson!);
            if (!string.Equals(def.WorkflowCode, workflowCode, StringComparison.Ordinal)) continue;
            res.Add(new { code = def.Code, name = def.Name, fields = def.Fields.Select(x => new { x.Name, x.Label, x.Type, x.Required }), details = (await DetailDefsAsync(def.Code, ct)).Select(d => new { code = d.Code, name = d.Name, fields = d.Fields.Select(x => new { x.Name, x.Label, x.Type, x.Required }) }) });
        }
        return res;
    }
}

/// <summary>同意前檢查必填欄位。</summary>
public sealed class DynamicWorkflowGuard : IWorkflowActionGuard
{
    private readonly DynamicService _svc;
    public DynamicWorkflowGuard(DynamicService svc) => _svc = svc;
    public Task BeforeActAsync(WfInstance instance, WfTask task, WfNode? node, TaskActionRequest request, CancellationToken ct)
        => request.Action == WfActions.Approve ? _svc.CheckRequiredAsync(instance, node, ct) : Task.CompletedTask;
}

/// <summary>讀取單據明細時，拿掉這個人看不到的欄位。</summary>
public sealed class DynamicDataFilter : IWorkflowDataFilter
{
    private readonly DynamicService _svc;
    public DynamicDataFilter(DynamicService svc) => _svc = svc;
    public Task<Dictionary<string, object?>> FilterAsync(WfInstance instance, long viewerId, Dictionary<string, object?> data, CancellationToken ct) => _svc.FilterDataAsync(instance, viewerId, data, ct);
}

public partial class DynamicService
{
    public async Task<Dictionary<string, object?>> FilterDataAsync(WfInstance instance, long viewerId, Dictionary<string, object?> data, CancellationToken ct)
    {
        if (!TryParseKey(instance.BusinessKey, out var code, out _)) return data;
        Published p;
        try { p = await GetAsync(code, ct); } catch (ServiceException) { return data; }
        foreach (var h in await HiddenForViewerAsync(instance, p, viewerId, ct)) data.Remove(h);
        return data;
    }
}
