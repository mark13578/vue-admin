using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MarkKe.Framework.Security;
using MarkKe.Common.Exceptions;

namespace MarkKe.Dynamic;

public record Published(DynForm Form, FormDef Def, string Table);

/// <summary>描述式表單的執行期服務：讀設計、檢查、存取資料、跑鉤子與規則。控制器與開發人員的程式都走這裡。</summary>
public partial class DynamicService
{
    private readonly DynamicDbContext _db;
    private readonly DynamicStore _store;
    private readonly IServiceProvider _sp;
    private readonly MarkKe.Data.MarkKeDbContext _core;

    public DynamicService(DynamicDbContext db, DynamicStore store, IServiceProvider sp, MarkKe.Data.MarkKeDbContext core) { _db = db; _store = store; _sp = sp; _core = core; }

    public long TenantId => _db.CurrentTenantId;
    public string TableOf(string code) => FormDef.TableName(TenantId, code);
    public IEnumerable<IDynamicHook> HooksOf(string code) => _sp.GetServices<IDynamicHook>().Where(h => string.Equals(h.FormCode, code, StringComparison.OrdinalIgnoreCase));

    /// <summary>取得已發布的表單。沒發布就不能使用。</summary>
    public async Task<Published> GetAsync(string code, CancellationToken ct = default)
    {
        var f = await _db.Forms.AsNoTracking().FirstOrDefaultAsync(x => x.Code == code, ct);
        if (f is null || f.Status != "1" || f.PublishedJson is null) throw new ServiceException("表單不存在或尚未發布");
        return new(f, FormDef.Parse(f.PublishedJson), f.TableName);
    }

    // ------------------------------------------------------------ 查詢
    public async Task<(List<Dictionary<string, object?>> Rows, long Total)> ListAsync(string code, ListQuery q, CancellationToken ct = default)
    {
        var p = await GetAsync(code, ct);
        if (p.Def.Kind == FormKinds.Tree) q.All = true;
        var res = await _store.ListAsync(p.Def, p.Table, q, ct);
        await LabelAsync(p.Def, res.Rows, ct);
        await AttachFilesAsync(p.Def, res.Rows, ct);
        return res;
    }

    /// <summary>取得一筆；主表會一併帶出明細（<c>details</c>）。</summary>
    public async Task<Dictionary<string, object?>> GetRowAsync(string code, long id, CancellationToken ct = default)
    {
        var p = await GetAsync(code, ct);
        var row = await _store.GetAsync(p.Def, p.Table, id, ct) ?? throw new ServiceException("資料不存在");
        await LabelAsync(p.Def, [row], ct);
        await AttachFilesAsync(p.Def, [row], ct);
        if (p.Def.Kind == FormKinds.Master)
        {
            var details = new Dictionary<string, object?>();
            foreach (var d in await DetailFormsAsync(code, ct)) { var lines = await _store.ByMasterAsync(d.Def, d.Table, id, ct); await LabelAsync(d.Def, lines, ct); details[d.Def.Code] = lines; }
            row["details"] = details;
        }
        return row;
    }

    private async Task<List<Published>> DetailFormsAsync(string masterCode, CancellationToken ct)
    {
        var forms = await _db.Forms.AsNoTracking().Where(f => f.ParentCode == masterCode && f.Status == "1" && f.PublishedJson != null).OrderBy(f => f.FormId).ToListAsync(ct);
        return forms.Select(f => new Published(f, FormDef.Parse(f.PublishedJson!), f.TableName)).ToList();
    }

    public async Task<List<FormDef>> DetailDefsAsync(string masterCode, CancellationToken ct = default) => (await DetailFormsAsync(masterCode, ct)).Select(d => d.Def).ToList();

    // ------------------------------------------------------------ 儲存
    private static readonly string[] EditableWfStatus = [null!, "", "rejected", "withdrawn"];
    private static bool Locked(FormDef def, Dictionary<string, object?>? old)
        => old is not null && !string.IsNullOrWhiteSpace(def.WorkflowCode) && old.TryGetValue(SystemColumns.WfStatus, out var s) && s is not null && !EditableWfStatus.Contains(s as string);

    /// <summary>新增（<paramref name="id"/> 為 null）或修改。<paramref name="body"/> 是欄位名 → 值；主表可帶 <c>details</c>。回傳資料編號。</summary>
    public async Task<long> SaveAsync(string code, long? id, JsonElement body, LoginUser? user, CancellationToken ct = default)
    {
        var p = await GetAsync(code, ct);
        if (p.Def.Kind == FormKinds.Detail && id is null) throw new ServiceException("明細請從主表一併儲存");
        var old = id is { } oid ? await _store.GetAsync(p.Def, p.Table, oid, ct) ?? throw new ServiceException("資料不存在") : null;
        if (Locked(p.Def, old)) throw new ServiceException("簽核中或已核准的資料不能修改");

        // 1) 請求值 → 欄位型別
        var request = new Dictionary<string, object?>();
        foreach (var f in p.Def.Fields)
        {
            if (f.Type == FieldTypes.Serial) continue;                      // 單號由系統產生，不吃請求值
            if (!f.InForm || f.ReadOnly) { if (old is null && f.Default is not null) request[f.Name] = Values.Coerce(RelaxRequired(f), f.Default); continue; }
            if (TryGet(body, f.Name, out var raw)) request[f.Name] = Values.Coerce(f, raw);
            else if (old is null) request[f.Name] = f.Default is not null ? Values.Coerce(f, f.Default) : Values.Coerce(f, null);
        }
        var row = old is null ? new Dictionary<string, object?>() : new Dictionary<string, object?>(old);
        foreach (var kv in request) row[kv.Key] = kv.Value;
        var snapshot = new Dictionary<string, object?>(row);

        long parentId = 0;
        if (p.Def.Kind == FormKinds.Tree)
        {
            parentId = TryGet(body, "parentId", out var pr) || TryGet(body, SystemColumns.ParentId, out pr) ? Convert.ToInt64(Values.Plain(pr) ?? 0L) : Convert.ToInt64(old?[SystemColumns.ParentId] ?? 0L);
            await CheckParentAsync(p, id, parentId, ct);
        }

        // 2) 明細
        var details = new Dictionary<string, List<Dictionary<string, object?>>>();
        var detailForms = p.Def.Kind == FormKinds.Master ? await DetailFormsAsync(code, ct) : [];
        if (body.ValueKind == JsonValueKind.Object && body.TryGetProperty("details", out var dj) && dj.ValueKind == JsonValueKind.Object)
            foreach (var d in detailForms)
                if (dj.TryGetProperty(d.Def.Code, out var arr) && arr.ValueKind == JsonValueKind.Array)
                    details[d.Def.Code] = arr.EnumerateArray().Select(item => BuildDetailRow(d.Def, item)).ToList();

        var ctx = new DynamicContext { Form = p.Def, Table = p.Table, Row = row, Old = old, Id = id, User = user, Services = _sp, Details = details };
        foreach (var h in HooksOf(code)) await h.BeforeSaveAsync(ctx, ct);
        await RuleRunner.RunAsync(p.Def, "beforeSave", row, _sp, null, ct);

        // 3) 要寫入的值：請求值 + 鉤子與規則改過的值
        var values = new Dictionary<string, object?>(request);
        foreach (var kv in row)
            if (p.Def.Field(kv.Key) is { } fd && (!snapshot.TryGetValue(kv.Key, out var before) || !Equals(before, kv.Value)))
                values[kv.Key] = Values.Coerce(RelaxRequired(fd), kv.Value);
        foreach (var f in p.Def.Fields.Where(f => f.Unique))
            if (values.TryGetValue(f.Name, out var uv) && uv is not null && await _store.ExistsAsync(p.Table, f.Name, uv, id, ct)) throw new ServiceException($"「{f.Label}」已經有相同的資料");

        await CheckRefsAsync(p.Def, values, ct);
        var fileOps = await PrepareFilesAsync(p.Def, values, old, id, ct);
        foreach (var d in detailForms) if (details.TryGetValue(d.Def.Code, out var lines)) foreach (var dr in lines) await CheckRefsAsync(d.Def, dr, ct);
        var now = DateTime.UtcNow; var by = user?.User.UserName;
        if (p.Def.Kind == FormKinds.Tree) values[SystemColumns.ParentId] = parentId;
        if (old is null) { values[SystemColumns.CreateBy] = by; values[SystemColumns.CreateTime] = now; }
        values[SystemColumns.UpdateBy] = by; values[SystemColumns.UpdateTime] = now;

        // 4) 寫入（主表與明細同一個交易）
        await using var tx = await _store.BeginAsync(ct);
        if (old is null)
            foreach (var f in p.Def.Fields.Where(f => f.Type == FieldTypes.Serial && f.Serial is not null))
                values[f.Name] = await NextSerialNoAsync(p.Def, f, row, ct);
        long rid;
        if (id is { } uid) { await _store.UpdateAsync(p.Table, uid, values, ct); rid = uid; }
        else rid = await _store.InsertAsync(p.Table, values, ct);
        foreach (var d in detailForms)
        {
            if (!details.TryGetValue(d.Def.Code, out var rows)) continue;
            await _store.DeleteByMasterAsync(d.Table, rid, ct);
            foreach (var dr in rows)
            {
                var dv = new Dictionary<string, object?>(dr) { [SystemColumns.MasterId] = rid, [SystemColumns.CreateBy] = by, [SystemColumns.CreateTime] = now, [SystemColumns.UpdateBy] = by, [SystemColumns.UpdateTime] = now };
                await _store.InsertAsync(d.Table, dv, ct);
            }
        }
        if (old is null) Log(code, rid, "create", user, null, null, "", "建立", null, "新增一筆");
        else
        {
            foreach (var f in p.Def.Fields) if (values.ContainsKey(f.Name)) Log(code, rid, "edit", user, null, null, f.Name, f.Label, old.GetValueOrDefault(f.Name), values[f.Name]);
            foreach (var d in detailForms) if (details.TryGetValue(d.Def.Code, out var dl)) Log(code, rid, "edit", user, null, null, d.Def.Code, d.Def.Name, "（原有明細）", $"{dl.Count} 列（整批更新）");
        }
        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        await ApplyFilesAsync(p.Def, fileOps, rid, ct);

        // 5) 儲存後
        ctx.Id = rid;
        var saved = await _store.GetAsync(p.Def, p.Table, rid, ct) ?? new();
        var after = new DynamicContext { Form = p.Def, Table = p.Table, Row = saved, Old = old, Id = rid, User = user, Services = _sp, Details = details };
        foreach (var h in HooksOf(code)) await h.AfterSaveAsync(after, ct);
        var changed = await RuleRunner.RunAsync(p.Def, "afterSave", saved, _sp, null, ct);
        if (changed.Count > 0) await _store.UpdateAsync(p.Table, rid, changed, ct);
        return rid;
    }

    /// <summary>依單號規則產生下一個單號（在儲存交易裡取號）。</summary>
    private async Task<string> NextSerialNoAsync(FormDef def, FieldDef f, IDictionary<string, object?> row, CancellationToken ct)
    {
        var rule = f.Serial!; var code = def.Code;
        string FieldValue(string name)
        {
            var v = row.TryGetValue(name, out var x) ? Values.Plain(x) : null;
            var s = v is DateTime dt ? dt.ToString("yyyy-MM-dd") : Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture);
            return string.IsNullOrWhiteSpace(s) ? throw new ServiceException($"「{f.Label}」要用到「{def.Field(name)?.Label ?? name}」的值，請先填寫") : s.Trim();
        }
        var now = DateTime.Now;
        var seq = await _store.NextSerialAsync(TenantId, code, f.Name, rule.ScopeKey(now, FieldValue), ct);
        return rule.Render(now, seq, FieldValue);
    }

    private static FieldDef RelaxRequired(FieldDef f) => new() { Name = f.Name, Label = f.Label, Type = f.Type, Length = f.Length, Scale = f.Scale, Options = f.Options, Required = false };

    private static bool TryGet(JsonElement body, string name, out JsonElement value)
    {
        value = default;
        if (body.ValueKind != JsonValueKind.Object) return false;
        foreach (var p in body.EnumerateObject()) if (string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)) { value = p.Value; return true; }
        return false;
    }

    private static Dictionary<string, object?> BuildDetailRow(FormDef def, JsonElement item)
    {
        var row = new Dictionary<string, object?>();
        foreach (var f in def.Fields)
        {
            if (!f.InForm || f.ReadOnly) { if (f.Default is not null) row[f.Name] = Values.Coerce(RelaxRequired(f), f.Default); continue; }
            if (TryGet(item, f.Name, out var raw)) row[f.Name] = Values.Coerce(f, raw);
            else row[f.Name] = f.Default is not null ? Values.Coerce(f, f.Default) : Values.Coerce(f, null);
        }
        return row;
    }

    private async Task CheckParentAsync(Published p, long? id, long parentId, CancellationToken ct)
    {
        if (parentId == 0) return;
        if (id == parentId) throw new ServiceException("上層不能選自己");
        var cur = parentId; var guard = 0;
        while (cur != 0 && guard++ < 1000)
        {
            var node = await _store.GetAsync(p.Def, p.Table, cur, ct) ?? throw new ServiceException("上層不存在");
            if (id is not null && cur == id) throw new ServiceException("上層不能選自己的下層");
            cur = Convert.ToInt64(node[SystemColumns.ParentId] ?? 0L);
            if (id is not null && cur == id) throw new ServiceException("上層不能選自己的下層");
        }
    }

    // ------------------------------------------------------------ 刪除
    public async Task DeleteAsync(string code, IReadOnlyList<long> ids, LoginUser? user, CancellationToken ct = default)
    {
        var p = await GetAsync(code, ct);
        if (p.Def.Kind == FormKinds.Detail) throw new ServiceException("明細請從主表一併儲存");
        var detailForms = p.Def.Kind == FormKinds.Master ? await DetailFormsAsync(code, ct) : [];
        var rows = new List<Dictionary<string, object?>>();
        foreach (var id in ids)
        {
            var row = await _store.GetAsync(p.Def, p.Table, id, ct) ?? throw new ServiceException("資料不存在");
            if (Locked(p.Def, row)) throw new ServiceException("簽核中或已核准的資料不能刪除");
            if (p.Def.Kind == FormKinds.Tree && await _store.CountChildrenAsync(p.Table, id, ct) > 0) throw new ServiceException("請先刪除下層資料");
            var ctx = new DynamicContext { Form = p.Def, Table = p.Table, Row = row, Old = row, Id = id, User = user, Services = _sp };
            foreach (var h in HooksOf(code)) await h.BeforeDeleteAsync(ctx, ct);
            rows.Add(row);
        }
        await using var tx = await _store.BeginAsync(ct);
        foreach (var d in detailForms) foreach (var id in ids) await _store.DeleteByMasterAsync(d.Table, id, ct);
        await _store.DeleteAsync(p.Table, ids, ct);
        foreach (var row in rows) Log(code, Convert.ToInt64(row[SystemColumns.Id]), "delete", user, null, null, "", "刪除", "一筆", null);
        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        await DeleteRowFilesAsync(p.Def, rows, ct);
        foreach (var row in rows)
        {
            var ctx = new DynamicContext { Form = p.Def, Table = p.Table, Row = row, Old = row, Id = Convert.ToInt64(row[SystemColumns.Id]), User = user, Services = _sp };
            foreach (var h in HooksOf(code)) await h.AfterDeleteAsync(ctx, ct);
        }
    }

    // ------------------------------------------------------------ 自訂按鈕
    public async Task<List<DynamicAction>> ActionsAsync(string code, CancellationToken ct = default)
    {
        await GetAsync(code, ct);
        return HooksOf(code).SelectMany(h => h.Actions).ToList();
    }

    public async Task<object?> ExecuteActionAsync(string code, long id, string key, LoginUser? user, CancellationToken ct = default)
    {
        var p = await GetAsync(code, ct);
        var row = await _store.GetAsync(p.Def, p.Table, id, ct) ?? throw new ServiceException("資料不存在");
        var hook = HooksOf(code).FirstOrDefault(h => h.Actions.Any(a => a.Key == key)) ?? throw new ServiceException("找不到這個動作");
        var ctx = new DynamicContext { Form = p.Def, Table = p.Table, Row = row, Old = row, Id = id, User = user, Services = _sp };
        return await hook.ExecuteActionAsync(key, ctx, ct);
    }
}
