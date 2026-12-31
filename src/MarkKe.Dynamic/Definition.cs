using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace MarkKe.Dynamic;

public static class FieldTypes
{
    public const string String = "string", Text = "text", Int = "int", Decimal = "decimal", Date = "date", DateTime = "datetime", Bool = "bool", Select = "select", Dict = "dict", User = "user", Dept = "dept", Serial = "serial", File = "file";
    public static readonly string[] All = [String, Text, Int, Decimal, Date, DateTime, Bool, Select, Dict, User, Dept, Serial, File];
}

public static class FormKinds
{
    public const string Single = "single", Master = "master", Detail = "detail", Tree = "tree";
    public static readonly string[] All = [Single, Master, Detail, Tree];
}

/// <summary>系統保留欄位（引擎自己維護，設計時不能用）。</summary>
public static class SystemColumns
{
    public const string Id = "id", CreateBy = "create_by", CreateTime = "create_time", UpdateBy = "update_by", UpdateTime = "update_time",
        ParentId = "parent_id", MasterId = "master_id", WfInstanceId = "wf_instance_id", WfStatus = "wf_status";
    public static readonly string[] Reserved = [Id, CreateBy, CreateTime, UpdateBy, UpdateTime, ParentId, MasterId, WfInstanceId, WfStatus, "tenant_id", "details"];
}

public class OptionDef { public string Value { get; set; } = ""; public string Label { get; set; } = ""; }

public class FieldDef
{
    /// <summary>欄位名（也是資料庫欄位名）：小寫英文開頭，英數字與底線。</summary>
    public string Name { get; set; } = "";
    public string Label { get; set; } = "";
    public string Type { get; set; } = FieldTypes.String;
    /// <summary>文字長度（string）；decimal 的小數位數用 <see cref="Scale"/>。</summary>
    public int Length { get; set; } = 100;
    public int Scale { get; set; } = 2;
    /// <summary>字典類型（<c>dict</c> 欄位用，對應「系統管理 → 字典管理」的字典類型）。</summary>
    public string? DictType { get; set; }
    /// <summary>單號規則（<c>serial</c> 欄位用）。新增資料時由系統依規則產生，不能手動填、不能修改，一定唯一。</summary>
    public SerialRule? Serial { get; set; }
    /// <summary>附件欄位：允許的副檔名（逗號分隔，例如 <c>.pdf,.docx</c>；空白 = 不限，危險類型一律禁止）。</summary>
    public string? Accept { get; set; }
    /// <summary>附件欄位：最多幾個檔案。</summary>
    public int MaxFiles { get; set; } = 5;
    /// <summary>附件欄位：單檔大小上限（MB），0 = 用全站儲存設定的上限。</summary>
    public int MaxFileMb { get; set; }
    public bool Required { get; set; }
    public bool Unique { get; set; }
    public string? Default { get; set; }
    public List<OptionDef> Options { get; set; } = new();
    public bool InList { get; set; } = true;
    public bool InSearch { get; set; }
    /// <summary>eq 相等、like 包含（文字）、range 區間（數字、日期）。</summary>
    public string SearchMode { get; set; } = "";
    public bool InForm { get; set; } = true;
    public bool ReadOnly { get; set; }
    public bool Sortable { get; set; }
    public int? Width { get; set; }
}

public class RuleDef
{
    /// <summary>beforeSave 儲存前、afterSave 儲存後、afterApproved 簽核核准後、afterRejected 簽核否決後。</summary>
    public string On { get; set; } = "beforeSave";
    public string Name { get; set; } = "";
    public List<RuleCondition> Conditions { get; set; } = new();
    /// <summary>setField 設定欄位值、reject 擋下並顯示訊息、notify 站內信通知使用者。</summary>
    public string Action { get; set; } = "setField";
    public string? Field { get; set; }
    public string? Value { get; set; }
    public string? Message { get; set; }
    /// <summary>notify：從哪個欄位取使用者編號；或固定使用者編號。</summary>
    public string? UserField { get; set; }
    public long? UserId { get; set; }
    public string? Title { get; set; }
    public string? Content { get; set; }
}

public class RuleCondition { public string Field { get; set; } = ""; public string Op { get; set; } = "eq"; public string Value { get; set; } = ""; }

public class FormDef
{
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string Kind { get; set; } = FormKinds.Single;
    /// <summary>明細表：所屬主表代碼。</summary>
    public string? ParentCode { get; set; }
    /// <summary>標題欄位：樹表節點名稱、簽核單據標題、明細摘要。</summary>
    public string? TitleField { get; set; }
    public string? WorkflowCode { get; set; }
    public string Icon { get; set; } = "form";
    /// <summary>選單要掛在哪個目錄（選單編號，必須是目錄）；空白 = 預設的「自訂表單」目錄。</summary>
    public long? MenuParentId { get; set; }
    public string? Remark { get; set; }
    public List<FieldDef> Fields { get; set; } = new();
    public List<RuleDef> Rules { get; set; } = new();

    private static readonly JsonSerializerOptions Opts = new() { PropertyNameCaseInsensitive = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, WriteIndented = false };
    public static FormDef Parse(string json) => JsonSerializer.Deserialize<FormDef>(json, Opts) ?? throw new InvalidOperationException("表單設定格式錯誤");
    public string ToJson() => JsonSerializer.Serialize(this, Opts);

    public FieldDef? Field(string name) => Fields.FirstOrDefault(f => f.Name == name);

    private static readonly Regex NameRx = new("^[a-z][a-z0-9_]{0,29}$", RegexOptions.Compiled);
    public static bool IsValidName(string? s) => s is not null && NameRx.IsMatch(s);

    /// <summary>檢查設定，回傳所有問題（空 = 通過）。<paramref name="lookup"/>：用代碼找其他表單（明細表檢查主表用）。</summary>
    public List<string> Validate(Func<string, FormDef?>? lookup = null)
    {
        var errs = new List<string>();
        if (!IsValidName(Code)) errs.Add("表單代碼必填：小寫英文開頭，只能用小寫英數字與底線，最長 30 字");
        if (string.IsNullOrWhiteSpace(Name)) errs.Add("表單名稱必填");
        if (!FormKinds.All.Contains(Kind)) errs.Add("表單種類不正確");
        if (Fields.Count == 0) errs.Add("至少要有一個欄位");
        var seen = new HashSet<string>();
        foreach (var f in Fields)
        {
            var who = string.IsNullOrWhiteSpace(f.Label) ? f.Name : f.Label;
            if (!IsValidName(f.Name)) { errs.Add($"欄位「{who}」的名稱不正確（小寫英文開頭，英數字與底線，最長 30 字）"); continue; }
            if (SystemColumns.Reserved.Contains(f.Name)) errs.Add($"欄位名稱「{f.Name}」是系統保留的，請換一個");
            if (!seen.Add(f.Name)) errs.Add($"欄位名稱「{f.Name}」重複");
            if (string.IsNullOrWhiteSpace(f.Label)) errs.Add($"欄位「{f.Name}」需要顯示名稱");
            if (!FieldTypes.All.Contains(f.Type)) errs.Add($"欄位「{who}」的型別不正確");
            if (f.Type == FieldTypes.String && (f.Length < 1 || f.Length > 2000)) errs.Add($"欄位「{who}」的長度要在 1 到 2000 之間（更長的請用「長文字」）");
            if (f.Type == FieldTypes.Decimal && (f.Scale < 0 || f.Scale > 8)) errs.Add($"欄位「{who}」的小數位數要在 0 到 8 之間");
            if (f.Type == FieldTypes.Serial)
            {
                if (Kind == FormKinds.Detail) errs.Add($"明細表不支援單號欄位「{who}」");
                if (f.Serial is null) errs.Add($"單號欄位「{who}」需要設定單號規則");
                else foreach (var e in f.Serial.Validate(n => Fields.Any(x => x.Name == n && x.Type != FieldTypes.Serial))) errs.Add($"單號欄位「{who}」：{e}");
                if (f.Required) errs.Add($"單號欄位「{who}」由系統產生，不用設必填");
            }
            if (f.Type == FieldTypes.File)
            {
                if (Kind == FormKinds.Detail) errs.Add($"明細表不支援附件欄位「{who}」");
                if (f.MaxFiles is < 1 or > 50) errs.Add($"附件欄位「{who}」的檔案數上限要在 1 到 50 之間");
                if (f.Unique) errs.Add($"附件欄位「{who}」不能設為唯一");
                if (!string.IsNullOrWhiteSpace(f.Accept) && f.Accept.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Any(x => !x.StartsWith('.') || x.Length < 2)) errs.Add($"附件欄位「{who}」的允許副檔名要像 .pdf,.docx");
            }
            if (f.Type == FieldTypes.Dict && string.IsNullOrWhiteSpace(f.DictType)) errs.Add($"欄位「{who}」要指定字典類型");
            if (f.Type == FieldTypes.Select && (f.Options.Count == 0 || f.Options.Any(o => string.IsNullOrWhiteSpace(o.Value) || string.IsNullOrWhiteSpace(o.Label)) || f.Options.Select(o => o.Value).Distinct().Count() != f.Options.Count))
                errs.Add($"下拉欄位「{who}」需要至少一個選項，且選項的值不能空白或重複");
            if (f.Unique && f.Type is FieldTypes.Text or FieldTypes.File) errs.Add($"長文字欄位「{who}」不能設為唯一");
        }
        if (Kind == FormKinds.Tree && Fields.All(f => f.Name != TitleField)) errs.Add("樹表需要指定標題欄位（節點名稱）");
        if (!string.IsNullOrEmpty(TitleField) && Field(TitleField!) is null) errs.Add("標題欄位不在欄位清單裡");
        if (Kind == FormKinds.Detail)
        {
            if (string.IsNullOrWhiteSpace(ParentCode)) errs.Add("明細表需要指定主表");
            else if (lookup is not null)
            {
                var parent = lookup(ParentCode!);
                if (parent is null) errs.Add($"找不到主表「{ParentCode}」（主表要先發布）");
                else if (parent.Kind != FormKinds.Master) errs.Add($"「{ParentCode}」不是主表");
            }
            if (!string.IsNullOrWhiteSpace(WorkflowCode)) errs.Add("明細表不能單獨綁定簽核流程，請綁在主表");
        }
        else if (!string.IsNullOrWhiteSpace(ParentCode)) errs.Add("只有明細表可以指定主表");
        foreach (var r in Rules)
        {
            var rn = string.IsNullOrWhiteSpace(r.Name) ? r.On : r.Name;
            if (r.On is not ("beforeSave" or "afterSave" or "afterApproved" or "afterRejected")) errs.Add($"規則「{rn}」的觸發時機不正確");
            if (r.Action is not ("setField" or "reject" or "notify")) errs.Add($"規則「{rn}」的動作不正確");
            if (r.Action == "setField" && (string.IsNullOrWhiteSpace(r.Field) || Field(r.Field!) is null)) errs.Add($"規則「{rn}」要設定的欄位不存在");
            if (r.Action == "reject" && r.On != "beforeSave") errs.Add($"規則「{rn}」：只有「儲存前」可以擋下儲存");
            if (r.Action == "reject" && string.IsNullOrWhiteSpace(r.Message)) errs.Add($"規則「{rn}」需要填擋下時顯示的訊息");
            if (r.Action == "notify" && string.IsNullOrWhiteSpace(r.UserField) && r.UserId is null) errs.Add($"規則「{rn}」需要指定通知對象（欄位或使用者）");
            if (r.Action == "notify" && string.IsNullOrWhiteSpace(r.Title)) errs.Add($"規則「{rn}」需要通知標題");
            foreach (var c in r.Conditions) if (Field(c.Field) is null && !SystemColumns.Reserved.Contains(c.Field)) errs.Add($"規則「{rn}」的條件欄位「{c.Field}」不存在");
        }
        return errs;
    }

    /// <summary>實體資料表名稱。預設租戶用 dx_代碼，其他租戶加上租戶編號，各租戶互相獨立。</summary>
    public static string TableName(long tenantId, string code, long defaultTenantId = 1) => tenantId == defaultTenantId ? $"dx_{code}" : $"dx_t{tenantId}_{code}";
}
