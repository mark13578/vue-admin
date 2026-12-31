using Microsoft.Extensions.DependencyInjection;
using MarkKe.Common.Abstractions;
using MarkKe.Common.Exceptions;
using MarkKe.Framework.Security;
using MarkKe.Workflow;

namespace MarkKe.Dynamic;

public partial class DynamicService
{
    public const string BusinessPrefix = "dyn:";
    public static string BusinessKeyOf(string code, long id) => $"{BusinessPrefix}{code}:{id}";

    /// <summary>把這筆資料送去簽核（用表單綁定的流程）。表單欄位會成為簽核的表單資料，可用在條件分支與「表單欄位指定簽核人」。</summary>
    public async Task<long> SubmitAsync(string code, long id, LoginUser user, CancellationToken ct = default)
    {
        var p = await GetAsync(code, ct);
        if (string.IsNullOrWhiteSpace(p.Def.WorkflowCode)) throw new ServiceException("這張表單沒有綁定簽核流程");
        var row = await _store.GetAsync(p.Def, p.Table, id, ct) ?? throw new ServiceException("資料不存在");
        if (Locked(p.Def, row)) throw new ServiceException("這筆資料已經在簽核中或已核准");

        var data = new Dictionary<string, object?> { ["formCode"] = code, ["rowId"] = id };
        foreach (var f in p.Def.Fields) if (row.TryGetValue(f.Name, out var v)) data[f.Name] = v;
        var title = $"{p.Def.Name}：" + (p.Def.TitleField is { } tf && row.TryGetValue(tf, out var tv) && tv is not null ? Convert.ToString(tv) : "#" + id);

        var serialField = p.Def.Fields.FirstOrDefault(f => f.Type == FieldTypes.Serial);
        var docNo = serialField is not null ? Convert.ToString(row.GetValueOrDefault(serialField.Name)) : null;
        if (!string.IsNullOrEmpty(docNo))                                   // 有單號：標題以單號為主，待辦列表才認得出是哪一張
        {
            var extra = p.Def.TitleField is { } tf2 && row.TryGetValue(tf2, out var tv2) && tv2 is not null ? " " + Convert.ToString(tv2) : "";
            title = $"{p.Def.Name}：{docNo}{extra}";
        }
        var wf = _sp.GetRequiredService<IWorkflowService>();
        var inst = await wf.StartAsync(new StartRequest { DefinitionCode = p.Def.WorkflowCode!, InitiatorId = user.UserId, Title = title, Data = data, BusinessKey = BusinessKeyOf(code, id), DocNo = docNo }, ct);
        // 流程可能一起單就結束（例如全部略過）：以起單後的實際狀態為準
        var status = inst.Status;
        await _store.UpdateAsync(p.Table, id, new() { [SystemColumns.WfInstanceId] = inst.InstanceId, [SystemColumns.WfStatus] = status }, ct);
        return inst.InstanceId;
    }

    /// <summary>簽核結束時回寫狀態並觸發鉤子與規則（由 <see cref="DynamicWorkflowListener"/> 呼叫）。</summary>
    public async Task OnWorkflowFinishedAsync(string code, long id, string result, CancellationToken ct = default)
    {
        Published p;
        try { p = await GetAsync(code, ct); } catch (ServiceException) { return; }
        var row = await _store.GetAsync(p.Def, p.Table, id, ct);
        if (row is null) return;
        await _store.UpdateAsync(p.Table, id, new() { [SystemColumns.WfStatus] = result }, ct);
        row[SystemColumns.WfStatus] = result;
        var ctx = new DynamicContext { Form = p.Def, Table = p.Table, Row = row, Old = row, Id = id, Services = _sp };
        foreach (var h in HooksOf(code)) await h.AfterWorkflowAsync(ctx, result, ct);
        var on = result == "approved" ? "afterApproved" : result == "rejected" ? "afterRejected" : null;
        if (on is not null)
        {
            var changed = await RuleRunner.RunAsync(p.Def, on, row, _sp, null, ct);
            if (changed.Count > 0) await _store.UpdateAsync(p.Table, id, changed, ct);
        }
    }
}

/// <summary>簽核結束時，找到對應的表單資料並回寫。業務編號格式為 <c>dyn:表單代碼:資料編號</c>。</summary>
public sealed class DynamicWorkflowListener : IWorkflowListener
{
    private readonly IServiceProvider _root;
    public DynamicWorkflowListener(IServiceProvider root) => _root = root;

    public async Task OnFinishedAsync(WfInstance instance, string result, CancellationToken ct)
    {
        var key = instance.BusinessKey;
        if (key is null || !key.StartsWith(DynamicService.BusinessPrefix)) return;
        var parts = key[DynamicService.BusinessPrefix.Length..].Split(':');
        if (parts.Length != 2 || !long.TryParse(parts[1], out var id)) return;
        using var scope = _root.CreateScope();
        if (scope.ServiceProvider.GetRequiredService<ITenantContext>() is TenantContext tc) tc.Use(instance.TenantId);
        await scope.ServiceProvider.GetRequiredService<DynamicService>().OnWorkflowFinishedAsync(parts[0], id, result, ct);
    }
}
