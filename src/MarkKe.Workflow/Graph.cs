using System.Text.Json;
using System.Text.Json.Serialization;

namespace MarkKe.Workflow;

/// <summary>節點類型。</summary>
public static class WfNodeTypes
{
    public const string Start = "start";
    public const string End = "end";
    /// <summary>簽核節點：產生待辦給一個或多個簽核人。</summary>
    public const string Approval = "approval";
    /// <summary>條件分支（互斥）：依條件只走其中一條。</summary>
    public const string Exclusive = "exclusive";
    /// <summary>並簽分流：同時走所有出線。</summary>
    public const string ParallelSplit = "parallelSplit";
    /// <summary>並簽匯合：等所有進線都到齊才往下。</summary>
    public const string ParallelJoin = "parallelJoin";
    /// <summary>子流程：用另一個已發布的流程開一張獨立的子單據，等它結束；同意就往下走，否決／撤回依 <see cref="WfNode.SubOnReject"/> 處理。</summary>
    public const string SubProcess = "subprocess";
    /// <summary>子流程最多可以巢狀幾層（主單 → 子單 → 孫單 …）。</summary>
    public const int MaxSubDepth = 3;
}

/// <summary>簽核人來源。</summary>
public static class ApproverTypes
{
    /// <summary>指定某個使用者（UserId）。</summary>
    public const string User = "user";
    /// <summary>某角色的所有成員（RoleId）。</summary>
    public const string Role = "role";
    /// <summary>某職務的所有成員（PostId）。</summary>
    public const string Post = "post";
    /// <summary>指定部門加職務（DeptId + PostId）：該部門裡擔任該職務的人。</summary>
    public const string DeptPost = "deptPost";
    /// <summary>起單人的部門主管。Level：1 = 所屬部門、2 = 上一層部門…；該層部門沒設主管時往上找第一個有主管的。</summary>
    public const string DeptLeader = "deptLeader";
    /// <summary>表單欄位裡填的使用者編號（Field；可以是單一編號或編號陣列）。</summary>
    public const string Field = "field";
    /// <summary>起單人自己（例如「回簽給起單人」）。</summary>
    public const string Initiator = "initiator";

    public static readonly string[] All = [User, Role, Post, DeptPost, DeptLeader, Field, Initiator];
}

public sealed class ApproverSpec
{
    public string Type { get; set; } = ApproverTypes.User;
    public long? UserId { get; set; }
    public long? RoleId { get; set; }
    public long? PostId { get; set; }
    public long? DeptId { get; set; }
    public int Level { get; set; } = 1;
    public string? Field { get; set; }
}

/// <summary>連線條件（只用在條件分支的出線）。多個條件須全部成立。</summary>
public sealed class WfCondition
{
    public string Field { get; set; } = "";
    /// <summary>eq、ne、gt、ge、lt、le、in（值用逗號分隔）、contains。</summary>
    public string Op { get; set; } = "eq";
    public string Value { get; set; } = "";
}

public sealed class WfEdge
{
    public string From { get; set; } = "";
    public string To { get; set; } = "";
    public List<WfCondition> Conditions { get; set; } = new();
    /// <summary>條件分支裡「其他情況」走這條。</summary>
    public bool IsDefault { get; set; }
}

public sealed class WfNode
{
    public string Id { get; set; } = "";
    public string Type { get; set; } = WfNodeTypes.Approval;
    public string Name { get; set; } = "";
    /// <summary>設計器畫布上的位置（只給畫面用，引擎不看）。</summary>
    public double? X { get; set; }
    public double? Y { get; set; }

    // ---- 以下只對簽核節點有意義 ----
    public List<ApproverSpec> Approvers { get; set; } = new();
    /// <summary>all = 會簽（全部同意）、any = 或簽（任一人同意）、ratio = 比例（同意人數達 <see cref="Ratio"/>%）。</summary>
    public string Mode { get; set; } = "all";
    public int Ratio { get; set; } = 50;
    /// <summary>簽核人剛好是起單人時：skip = 自動略過這一關、up = 改找上一級（只對部門主管有效，其他來源等同 skip）、allow = 照常簽。</summary>
    public string SelfRule { get; set; } = "skip";
    /// <summary>待辦逾時小時數，0 = 不逾時。</summary>
    public int TimeoutHours { get; set; }
    /// <summary>逾時後除了通知，還要自動做什麼：notify 只通知、approve 自動同意、returnInitiator 退回起單人、reject 否決、escalate 轉給簽核人的上級主管。</summary>
    public string TimeoutAction { get; set; } = "notify";

    // ---- 以下只對子流程節點有意義 ----
    /// <summary>要呼叫的流程代碼（起子單時使用當時已發布的最新版本）。</summary>
    public string? SubDefinitionCode { get; set; }
    /// <summary>子單被否決或撤回時主單怎麼辦：reject = 主單也否決（預設）、return = 主單退回起單人。</summary>
    public string SubOnReject { get; set; } = "reject";
    /// <summary>子單同意後，是否把子單的表單資料帶回主單（同名欄位以子單為準）；預設不帶回。</summary>
    public bool SubCopyBack { get; set; }

    /// <summary>這一關的表單欄位權限（綁定這個流程的自訂表單）。沒列出的欄位 = 唯讀。</summary>
    public List<WfFieldPerm> FieldPerms { get; set; } = new();
    /// <summary>這一關對明細表的權限（可否新增、刪除列）。沒列出 = 都不行。</summary>
    public List<WfDetailPerm> DetailPerms { get; set; } = new();
}

public static class WfFieldModes
{
    public const string Hidden = "hidden", ReadOnly = "readonly", Edit = "edit", Required = "required";
    public static readonly string[] All = [Hidden, ReadOnly, Edit, Required];
}

/// <summary>某個表單欄位在某一關的權限。<see cref="Field"/> 是欄位名；明細欄位寫成「明細表代碼.欄位名」。</summary>
public sealed class WfFieldPerm
{
    public string Form { get; set; } = "";
    public string Field { get; set; } = "";
    public string Mode { get; set; } = WfFieldModes.ReadOnly;
}

public sealed class WfDetailPerm
{
    public string Form { get; set; } = "";
    public string Detail { get; set; } = "";
    public bool CanAdd { get; set; }
    public bool CanDelete { get; set; }
}

/// <summary>流程圖：節點與連線。存成 JSON；之後的「簽核線」精靈與 bpmn.js 畫布都轉成這個格式。</summary>
public sealed class WfGraph
{
    public List<WfNode> Nodes { get; set; } = new();
    public List<WfEdge> Edges { get; set; } = new();

    private static readonly JsonSerializerOptions Options = new() { PropertyNameCaseInsensitive = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase, WriteIndented = false,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static WfGraph Parse(string json)
    {
        try { return JsonSerializer.Deserialize<WfGraph>(json, Options) ?? new WfGraph(); }
        catch (JsonException ex) { throw new MarkKe.Common.Exceptions.ServiceException("流程圖格式不正確：" + ex.Message); }
    }

    public string ToJson() => JsonSerializer.Serialize(this, Options);

    [JsonIgnore] public WfNode? Start => Nodes.FirstOrDefault(n => n.Type == WfNodeTypes.Start);
    public WfNode? Node(string id) => Nodes.FirstOrDefault(n => n.Id == id);
    public IEnumerable<WfEdge> Out(string id) => Edges.Where(e => e.From == id);
    public int InCount(string id) => Edges.Count(e => e.To == id);

    /// <summary>檢查流程圖；回傳所有問題（空 = 通過）。發布前必須通過。</summary>
    public List<string> Validate()
    {
        var errs = new List<string>();
        if (Nodes.Count == 0) { errs.Add("流程沒有任何節點"); return errs; }
        var ids = new HashSet<string>();
        foreach (var n in Nodes)
        {
            if (string.IsNullOrWhiteSpace(n.Id)) errs.Add("有節點沒有編號");
            else if (!ids.Add(n.Id)) errs.Add($"節點編號重複：{n.Id}");
        }
        string Label(WfNode n) => string.IsNullOrWhiteSpace(n.Name) ? n.Id : $"{n.Name}（{n.Id}）";
        foreach (var n in Nodes)
            foreach (var fp in n.FieldPerms)
                if (!WfFieldModes.All.Contains(fp.Mode)) errs.Add($"關卡「{(string.IsNullOrWhiteSpace(n.Name) ? n.Id : n.Name)}」的欄位權限「{fp.Field}」模式不正確");
        if (Nodes.Count(n => n.Type == WfNodeTypes.Start) != 1) errs.Add("必須有且只有一個開始節點");
        if (!Nodes.Any(n => n.Type == WfNodeTypes.End)) errs.Add("至少要有一個結束節點");
        foreach (var e in Edges)
        {
            if (!ids.Contains(e.From) || !ids.Contains(e.To)) errs.Add($"連線 {e.From} → {e.To} 指向不存在的節點");
            if (e.From == e.To) errs.Add($"節點 {e.From} 連到自己");
        }
        if (errs.Count > 0) return errs;

        foreach (var n in Nodes)
        {
            var outs = Out(n.Id).ToList();
            var ins = InCount(n.Id);
            switch (n.Type)
            {
                case WfNodeTypes.Start:
                    if (ins > 0) errs.Add("開始節點不能有進線");
                    if (outs.Count != 1) errs.Add("開始節點必須有一條出線");
                    break;
                case WfNodeTypes.End:
                    if (outs.Count > 0) errs.Add($"結束節點 {Label(n)} 不能有出線");
                    if (ins == 0) errs.Add($"結束節點 {Label(n)} 沒有進線");
                    break;
                case WfNodeTypes.Approval:
                    if (outs.Count != 1) errs.Add($"簽核節點 {Label(n)} 必須有一條出線（要分流請用分支節點）");
                    if (ins == 0) errs.Add($"簽核節點 {Label(n)} 沒有進線");
                    if (n.Approvers.Count == 0) errs.Add($"簽核節點 {Label(n)} 沒有設定簽核人");
                    foreach (var a in n.Approvers) CheckApprover(a, Label(n), errs);
                    if (n.Mode is not ("all" or "any" or "ratio")) errs.Add($"簽核節點 {Label(n)} 的簽核方式只能是 all、any、ratio");
                    if (n.Mode == "ratio" && n.Ratio is < 1 or > 100) errs.Add($"簽核節點 {Label(n)} 的比例必須在 1–100");
                    if (n.SelfRule is not ("skip" or "up" or "allow")) errs.Add($"簽核節點 {Label(n)} 的起單人規則只能是 skip、up、allow");
                    if (n.TimeoutHours < 0) errs.Add($"簽核節點 {Label(n)} 的逾時時數不能是負數");
                    if (n.TimeoutAction is not ("notify" or "approve" or "returnInitiator" or "reject" or "escalate")) errs.Add($"簽核節點 {Label(n)} 的逾時處理方式不正確");
                    if (n.TimeoutAction != "notify" && n.TimeoutHours <= 0) errs.Add($"簽核節點 {Label(n)} 設定了逾時自動處理，請同時設定逾時時數");
                    break;
                case WfNodeTypes.SubProcess:
                    if (outs.Count != 1) errs.Add($"子流程 {Label(n)} 必須有一條出線");
                    if (ins == 0) errs.Add($"子流程 {Label(n)} 沒有進線");
                    if (string.IsNullOrWhiteSpace(n.SubDefinitionCode)) errs.Add($"子流程 {Label(n)} 沒有選擇要呼叫的流程");
                    if (n.SubOnReject is not ("reject" or "return")) errs.Add($"子流程 {Label(n)} 的否決處理只能是 reject 或 return");
                    break;
                case WfNodeTypes.Exclusive:
                    if (ins == 0) errs.Add($"條件分支 {Label(n)} 沒有進線");
                    if (outs.Count < 2) errs.Add($"條件分支 {Label(n)} 至少要有兩條出線");
                    if (outs.Count(e => e.IsDefault) > 1) errs.Add($"條件分支 {Label(n)} 只能有一條「其他情況」出線");
                    foreach (var e in outs.Where(e => !e.IsDefault && e.Conditions.Count == 0)) errs.Add($"條件分支 {Label(n)} 的出線 → {e.To} 沒有設定條件（或標為其他情況）");
                    foreach (var c in outs.SelectMany(e => e.Conditions))
                        if (string.IsNullOrWhiteSpace(c.Field) || c.Op is not ("eq" or "ne" or "gt" or "ge" or "lt" or "le" or "in" or "contains")) errs.Add($"條件分支 {Label(n)} 有不完整或不支援的條件");
                    break;
                case WfNodeTypes.ParallelSplit:
                    if (ins == 0) errs.Add($"並簽分流 {Label(n)} 沒有進線");
                    if (outs.Count < 2) errs.Add($"並簽分流 {Label(n)} 至少要有兩條出線");
                    break;
                case WfNodeTypes.ParallelJoin:
                    if (ins < 2) errs.Add($"並簽匯合 {Label(n)} 至少要有兩條進線");
                    if (outs.Count != 1) errs.Add($"並簽匯合 {Label(n)} 必須有一條出線");
                    break;
                default:
                    errs.Add($"節點 {n.Id} 的類型 {n.Type} 不支援");
                    break;
            }
            if (n.Type != WfNodeTypes.Exclusive && outs.Any(e => e.Conditions.Count > 0 || e.IsDefault)) errs.Add($"節點 {Label(n)} 的出線不能設條件（只有條件分支可以）");
        }
        if (errs.Count > 0) return errs;

        // 每個節點都要走得到；不允許迴圈（退回用動作處理，不是畫迴圈）
        var seen = new HashSet<string>();
        var stack = new Stack<string>(); stack.Push(Start!.Id);
        while (stack.Count > 0) { var id = stack.Pop(); if (seen.Add(id)) foreach (var e in Out(id)) stack.Push(e.To); }
        foreach (var n in Nodes.Where(n => !seen.Contains(n.Id))) errs.Add($"節點 {Label(n)} 從開始節點走不到");
        if (HasCycle()) errs.Add("流程圖不能有迴圈（要退回請用「退回」動作）");
        return errs;
    }

    private static void CheckApprover(ApproverSpec a, string where, List<string> errs)
    {
        bool bad = a.Type switch
        {
            ApproverTypes.User => a.UserId is null,
            ApproverTypes.Role => a.RoleId is null,
            ApproverTypes.Post => a.PostId is null,
            ApproverTypes.DeptPost => a.DeptId is null || a.PostId is null,
            ApproverTypes.DeptLeader => a.Level < 1,
            ApproverTypes.Field => string.IsNullOrWhiteSpace(a.Field),
            ApproverTypes.Initiator => false,
            _ => true
        };
        if (bad) errs.Add($"簽核節點 {where} 有不完整或不支援的簽核人設定（{a.Type}）");
    }

    private bool HasCycle()
    {
        var state = new Dictionary<string, int>();
        bool Visit(string id)
        {
            state[id] = 1;
            foreach (var e in Out(id))
            {
                if (state.TryGetValue(e.To, out var s)) { if (s == 1) return true; }
                else if (Visit(e.To)) return true;
            }
            state[id] = 2;
            return false;
        }
        return Nodes.Where(n => !state.ContainsKey(n.Id)).Any(n => Visit(n.Id));
    }
}
