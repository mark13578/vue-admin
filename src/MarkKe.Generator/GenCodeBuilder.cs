using System.Net;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using MarkKe.Common.Exceptions;
using MarkKe.Data.Entities;
using Scriban;
using Scriban.Runtime;

namespace MarkKe.Generator;

/// <summary>一個產生出來的檔案：預覽鍵（前端分頁標籤用）、相對路徑、內容。</summary>
public record GeneratedFile(string PreviewKey, string RelativePath, string Content);

/// <summary>
/// 依 gen_table / gen_table_column 設定，以 Scriban 範本（Templates/*.sbn，內嵌資源）產生程式碼。
/// 欄位層級的片段（篩選條件、表單項目…）在此以 C# 組出，讓範本檔維持簡潔。
/// </summary>
public static class GenCodeBuilder
{
    private static readonly Regex ClassNameRx = new(@"^[A-Z][A-Za-z0-9]*$", RegexOptions.Compiled);
    private static readonly Regex PackageRx = new(@"^[A-Za-z][A-Za-z0-9_]*(\.[A-Za-z][A-Za-z0-9_]*)*$", RegexOptions.Compiled);
    private static readonly Regex SegmentRx = new(@"^[A-Za-z][A-Za-z0-9]*$", RegexOptions.Compiled);
    private static readonly Regex DictRx = new(@"^[A-Za-z][A-Za-z0-9_]*$", RegexOptions.Compiled);

    public static List<GeneratedFile> Build(GenTable t, GenTable? sub = null)
    {
        Validate(t, sub);
        var model = BuildModel(t, sub);

        string tree = t.TplCategory switch { "tree" => ".tree", "sub" => ".sub", _ => "" };
        var vars = new[]
        {
            ("vm/csharp/domain.cs.vm",     $"MarkKe.Data/Entities/{t.ClassName}.cs",                          "domain.cs.sbn"),
            ("vm/csharp/service.cs.vm",    $"{t.PackageName}/Services/{t.ClassName}Service.cs",              $"service{tree}.cs.sbn"),
            ("vm/csharp/controller.cs.vm", $"MarkKe.Admin/Controllers/{t.ClassName}Controller.cs",            $"controller{(tree == ".tree" ? tree : "")}.cs.sbn"),
            ("vm/js/api.js.vm",            $"ui/src/api/{t.ModuleName}/{t.BusinessName}.js",                 "api.js.sbn"),
            ("vm/vue/index.vue.vm",        $"ui/src/views/{t.ModuleName}/{t.BusinessName}/index.vue",        $"index{tree}.vue.sbn"),
            ("vm/sql/sql.vm",              $"sql/{t.BusinessName}Menu.sql",                                  "menu.sql.sbn"),
        };

        var files = new List<GeneratedFile>();
        foreach (var (key, path, tpl) in vars)
        {
            files.Add(new GeneratedFile(key, path, Render(tpl, model)));
            // 主子表：緊接在主實體之後多產生一個子實體（沿用同一份實體範本，以子表自己的設定渲染）
            if (sub is not null && key == "vm/csharp/domain.cs.vm")
                files.Add(new GeneratedFile("vm/csharp/sub-domain.cs.vm", $"MarkKe.Data/Entities/{sub.ClassName}.cs", Render("domain.cs.sbn", BuildModel(sub, null, asCrud: true))));
        }
        return files;
    }

    // ------------------------------------------------------------------ 驗證
    /// <summary>儲存設定時的驗證：只檢查會被寫進程式碼／路徑的識別字，不要求範本類型。</summary>
    public static void ValidateNames(GenTable t)
    {
        if (!ClassNameRx.IsMatch(t.ClassName ?? "")) throw new ServiceException("實體類別名稱只能由英文字母與數字組成，且須以大寫字母開頭");
        if (!PackageRx.IsMatch(t.PackageName ?? "")) throw new ServiceException("產生套件路徑格式不正確（例如 MarkKe.System）");
        if (!SegmentRx.IsMatch(t.ModuleName ?? "")) throw new ServiceException("模組名稱只能由英文字母與數字組成");
        if (!SegmentRx.IsMatch(t.BusinessName ?? "")) throw new ServiceException("業務名稱只能由英文字母與數字組成");
        if (!DbSchemaReader.IsValidIdentifier(t.TableName)) throw new ServiceException("資料表名稱不合法");
        foreach (var c in t.Columns)
        {
            if (!DbSchemaReader.IsValidIdentifier(c.ColumnName ?? "")) throw new ServiceException($"欄位名稱不合法：{c.ColumnName}");
            if (c.JavaField is { Length: > 0 } f && !DbSchemaReader.IsValidIdentifier(f)) throw new ServiceException($"欄位屬性名稱不合法：{f}");
            if (!string.IsNullOrEmpty(c.DictType) && !DictRx.IsMatch(c.DictType)) throw new ServiceException($"字典類型不合法：{c.DictType}");
        }
    }

    /// <summary>產生程式碼前的完整驗證。</summary>
    public static void Validate(GenTable t, GenTable? sub = null)
    {
        if (t.TplCategory is not ("crud" or "tree" or "sub"))
            throw new ServiceException($"不支援的範本類型：{t.TplCategory}");
        if (t.Columns.Count == 0) throw new ServiceException("資料表沒有任何欄位");
        if (t.Columns.Count(c => c.IsPk == "1") != 1) throw new ServiceException("資料表必須且僅能有一個主鍵欄位（暫不支援複合主鍵）");
        ValidateNames(t);
        if (t.TplCategory == "tree") ValidateTree(t);
        if (t.TplCategory == "sub") ValidateSub(t, sub);
    }

    /// <summary>主子表檢查：子表須已匯入且有單一主鍵，關聯欄位型別需與主表主鍵相同（long / int / string）。</summary>
    internal static void ValidateSub(GenTable t, GenTable? sub)
    {
        if (string.IsNullOrWhiteSpace(t.SubTableName) || string.IsNullOrWhiteSpace(t.SubTableFkName))
            throw new ServiceException("主子表必須設定「關聯子表」與「子表關聯外鍵」");
        if (sub is null) throw new ServiceException($"子表「{t.SubTableName}」尚未匯入產生器，請先匯入");
        if (sub.TableName == t.TableName) throw new ServiceException("子表不可與主表相同");
        if (sub.ClassName == t.ClassName) throw new ServiceException("子表的實體類別名稱不可與主表相同");
        ValidateNames(sub);
        if (sub.Columns.Count(c => c.IsPk == "1") != 1) throw new ServiceException("子表必須且僅能有一個主鍵欄位");
        var fk = sub.Columns.FirstOrDefault(c => c.ColumnName == t.SubTableFkName)
            ?? throw new ServiceException($"子表沒有關聯欄位：{t.SubTableFkName}");
        if (fk.IsPk == "1") throw new ServiceException("子表關聯外鍵不可是子表自己的主鍵");
        var pk = t.Columns.Single(c => c.IsPk == "1");
        if (fk.JavaType != pk.JavaType || pk.JavaType is not ("Long" or "Integer" or "String"))
            throw new ServiceException("子表關聯外鍵的型別必須與主表主鍵相同，且只支援 Long、Integer、String");
    }

    /// <summary>樹表設定檢查：樹編碼必須是主鍵，上級欄位型別需與主鍵相同（long / int / string）。</summary>
    internal static void ValidateTree(GenTable t)
    {
        var (code, parent, name) = ReadTreeOptions(t);
        if (code is null || parent is null || name is null)
            throw new ServiceException("樹表必須設定「樹編碼欄位」「樹上級欄位」「樹名稱欄位」");
        var cols = t.Columns;
        var pk = cols.Single(c => c.IsPk == "1");
        var codeCol = cols.FirstOrDefault(c => c.ColumnName == code) ?? throw new ServiceException($"樹編碼欄位不存在：{code}");
        var parentCol = cols.FirstOrDefault(c => c.ColumnName == parent) ?? throw new ServiceException($"樹上級欄位不存在：{parent}");
        if (!cols.Any(c => c.ColumnName == name)) throw new ServiceException($"樹名稱欄位不存在：{name}");
        if (codeCol.ColumnName != pk.ColumnName) throw new ServiceException("樹編碼欄位必須是主鍵欄位");
        if (parentCol.ColumnName == pk.ColumnName) throw new ServiceException("樹上級欄位不可與主鍵相同");
        if (parentCol.JavaType != pk.JavaType || pk.JavaType is not ("Long" or "Integer" or "String"))
            throw new ServiceException("樹上級欄位的型別必須與主鍵相同，且只支援 Long、Integer、String");
    }

    internal static (string? code, string? parent, string? name) ReadTreeOptions(GenTable t)
        => (NullIfEmpty(ReadOption(t.Options, "treeCode")), NullIfEmpty(ReadOption(t.Options, "treeParentCode")), NullIfEmpty(ReadOption(t.Options, "treeName")));

    private static string? NullIfEmpty(string? s) => string.IsNullOrWhiteSpace(s) ? null : s;

    // ------------------------------------------------------------------ 範本
    private static string Render(string templateName, object model)
    {
        var asm = typeof(GenCodeBuilder).Assembly;
        var resName = asm.GetManifestResourceNames().Single(n => n.EndsWith("." + templateName, StringComparison.Ordinal));
        using var rd = new StreamReader(asm.GetManifestResourceStream(resName)!, Encoding.UTF8);
        var template = Template.Parse(rd.ReadToEnd(), templateName);
        if (template.HasErrors) throw new InvalidOperationException($"範本 {templateName} 語法錯誤：{string.Join("; ", template.Messages)}");

        var script = new ScriptObject();
        script.Import(model, renamer: m => ToSnake(m.Name));
        var ctx = new TemplateContext { MemberRenamer = m => ToSnake(m.Name), StrictVariables = true };
        ctx.PushGlobal(script);
        return Regex.Replace(template.Render(ctx).Replace("\r\n", "\n"), @"[ \t]+(?=\n)", "");   // 清除尾端空白
    }

    private static string ToSnake(string name)
        => Regex.Replace(name, "(?<=[a-z0-9])(?=[A-Z])", "_").ToLowerInvariant();

    // ------------------------------------------------------------------ 模型
    private static TableView BuildModel(GenTable t, GenTable? sub, bool asCrud = false)
    {
        int colNum = t.FormColNum is >= 1 and <= 3 ? t.FormColNum : 1;
        bool isTree = !asCrud && t.TplCategory == "tree";
        var (_, treeParentName, treeNameName) = isTree ? ReadTreeOptions(t) : (null, null, null);
        var cols = t.Columns.OrderBy(c => c.Sort)
            .Select(c => new ColView(c, t.ClassName, 24 / colNum, isTree && c.ColumnName == treeParentName, isTree && c.ColumnName == treeNameName)).ToList();
        var pk = cols.Single(c => c.IsPk);
        var parentCol = cols.FirstOrDefault(c => c.IsTreeParent);
        var nameCol = cols.FirstOrDefault(c => c.IsTreeName);

        var between = cols.Where(c => c.IsQueryEnabled && c.QueryType == "BETWEEN" && !c.IsString).ToList();
        var queryCols = cols.Where(c => c.IsQueryEnabled).ToList();
        var formCols = cols.Where(c => !c.IsPk && !c.IsTreeParent && (c.IsInsert || c.IsEdit)).ToList();
        var listCols = cols.Where(c => c.IsList).ToList();
        // 樹表：名稱欄位放第一欄（el-table 的展開箭頭出現在第一欄），其餘依序
        var treeListCols = nameCol is null ? listCols : new[] { nameCol }.Concat(listCols.Where(c => !c.IsTreeName)).ToList();
        var dicts = cols.Where(c => c.HasDict && (c.IsQueryEnabled || c.IsList || formCols.Contains(c))).Select(c => c.DictType).Distinct().ToList();

        // 主子表：子表欄位（排除主鍵與關聯外鍵，其餘可新增／修改者才出現在子表格內）
        ColView? subPk = null, subFk = null; List<ColView> subCols = new(); var subCells = new List<string>(); var subChecks = new List<string>();
        string subListProp = "";
        if (!asCrud && sub is not null)
        {
            var sv = sub.Columns.OrderBy(c => c.Sort).Select(c => new ColView(c, sub.ClassName, 24)).ToList();
            subPk = sv.Single(c => c.IsPk);
            subFk = sv.Single(c => c.ColumnName == t.SubTableFkName);
            subCols = sv.Where(c => !c.IsPk && c != subFk && (c.IsInsert || c.IsEdit)).ToList();
            subListProp = sub.ClassName + "List";
            subCells = subCols.Select(c => c.SubCell).ToList();
            subChecks = subCols.Where(c => c.IsRequired).Select(c =>
                $"if (entity.{subListProp}.Any(s => {(c.IsString ? $"string.IsNullOrWhiteSpace(s.{c.PropName})" : $"s.{c.PropName} is null")})) return \"{Cs(OneLine(sub.FunctionName, sub.TableName))}的{Cs(c.Label)}不可為空\";").ToList();
            dicts.AddRange(subCols.Where(c => c.HasDict && c.HtmlType is "select" or "radio" or "checkbox").Select(c => c.DictType));
            dicts = dicts.Distinct().ToList();
        }

        var parent = ReadOption(t.Options, "parentMenuId");
        string perm = $"{t.ModuleName}:{t.BusinessName}";

        return new TableView
        {
            ClassName = t.ClassName,
            TableName = t.TableName,
            TableComment = OneLine(t.TableComment, t.TableName),
            ModuleName = t.ModuleName!,
            BusinessName = t.BusinessName!,
            FunctionName = OneLine(t.FunctionName, t.TableName),
            FunctionNameSql = OneLine(t.FunctionName, t.TableName).Replace("'", "''"),
            FormDialogWidth = (!asCrud && sub is not null) ? "1000px" : colNum == 1 ? "600px" : colNum == 2 ? "800px" : "1000px",
            PackageName = t.PackageName!,
            Author = OneLine(t.FunctionAuthor, "markke"),
            GenDate = DateTime.Now.ToString("yyyy-MM-dd"),
            Permission = perm,
            ParentMenuId = long.TryParse(parent, out var pid) ? pid : 0,
            PkProp = pk.PropName, PkField = pk.Field, PkCsType = pk.CsType, PkIsIncrement = pk.IsIncrement,
            PkIsString = pk.IsString,
            Columns = cols,
            EntityMembers = string.Join("\n\n", cols.Select(c => c.EntityMember))
                + (subListProp.Length > 0 ? $"\n\n/// <summary>{Xml(OneLine(sub!.FunctionName, sub.TableName))}（非資料庫欄位，隨主檔一併讀寫）</summary>\n[NotMapped]\npublic List<{sub.ClassName}> {subListProp} {{ get; set; }} = new();" : ""),
            IsSub = subListProp.Length > 0,
            SubClassName = sub?.ClassName ?? "",
            SubFunctionName = OneLine(sub?.FunctionName, sub?.TableName ?? ""),
            SubListProp = subListProp,
            SubListField = subListProp.Length > 0 ? JsonNamingPolicy.CamelCase.ConvertName(subListProp) : "",
            SubPkProp = subPk?.PropName ?? "", SubPkField = subPk?.Field ?? "",
            SubFkProp = subFk?.PropName ?? "",
            SubPkInit = subPk is null ? "" : subPk.IsIncrement ? $"s.{subPk.PropName} = default;"
                : subPk.IsString ? $"if (string.IsNullOrEmpty(s.{subPk.PropName})) s.{subPk.PropName} = Guid.NewGuid().ToString(\"N\");" : "",
            SubCells = subCells,
            SubRequiredChecks = subChecks,
            QueryColumns = queryCols,
            ListColumns = listCols,
            FormColumns = formCols,
            IsTree = isTree,
            TreeListColumns = treeListCols,
            ParentProp = parentCol?.PropName ?? "", ParentField = parentCol?.Field ?? "", ParentCsType = parentCol?.CsType ?? "",
            NameProp = nameCol?.PropName ?? "", NameField = nameCol?.Field ?? "",
            RootLiteral = pk.IsString ? "\"0\"" : "0", RootJs = pk.IsString ? "'0'" : "0",
            ParentLabel = Html(parentCol?.Label ?? ""),
            HasBetween = between.Count > 0,
            BetweenColumns = between,
            ServiceBetweenDecl = string.Concat(between.Select(c => $", {c.CsType}? begin{c.PropName} = null, {c.CsType}? end{c.PropName} = null")),
            ControllerBetweenDecl = string.Concat(between.Select(c => $", [FromQuery] {c.CsType}? begin{c.PropName}, [FromQuery] {c.CsType}? end{c.PropName}")),
            BetweenCallArgs = string.Concat(between.Select(c => $", begin{c.PropName}: begin{c.PropName}, end{c.PropName}: end{c.PropName}")),
            HasDict = dicts.Count > 0,
            DictNames = string.Join(", ", dicts),
            DictArgs = string.Join(", ", dicts.Select(d => $"\"{d}\"")),
            FormColSpan = 24 / colNum,
            HasCheckbox = formCols.Any(c => c.HtmlType == "checkbox"),
            HasDateRange = between.Any(c => c.IsDate),
        };
    }

    private static string? ReadOption(string? json, string key)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            using var doc = JsonDocument.Parse(json);
            return doc.RootElement.TryGetProperty(key, out var v) ? (v.ValueKind == JsonValueKind.String ? v.GetString() : v.ToString()) : null;
        }
        catch (JsonException) { return null; }
    }

    // ------------------------------------------------------------------ 字串輔助
    /// <summary>單行化並移除會破壞 C# 字串、JS 字串、XML 註解或 HTML 的字元（引號、反斜線、角括號、&amp;、控制字元）。</summary>
    internal static string OneLine(string? s, string fallback)
    {
        var cleaned = string.IsNullOrWhiteSpace(s) ? "" : Regex.Replace(s, @"[""\\<>&'\p{Cc}]+", " ").Trim();
        return cleaned.Length == 0 ? fallback : cleaned;
    }

    internal static string Xml(string s) => WebUtility.HtmlEncode(s);
    internal static string Html(string s) => WebUtility.HtmlEncode(s);
    internal static string Js(string s) =>
        s.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("<", "\\u003c").Replace("\r", " ").Replace("\n", " ");
    internal static string Cs(string s) => s.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\r", " ").Replace("\n", " ");

    /// <summary>每行縮排 n 個空白。片段只用「相對」縮排；與範本對齊的絕對縮排由 Scriban 對多行值自動補上。</summary>
    internal static string Indent(string block, int n)
        => string.Join("\n", block.Split('\n').Select(l => l.Length == 0 ? l : new string(' ', n) + l));

    internal static string Wrap(string open, string inner, string close)
        => open + "\n" + Indent(inner, 2) + "\n" + close;

    internal static string Pascal(string name)
    {
        var parts = name.Split('_', StringSplitOptions.RemoveEmptyEntries);
        var sb = new StringBuilder();
        foreach (var p in parts) sb.Append(char.ToUpperInvariant(p[0])).Append(p.AsSpan(1));
        return sb.Length == 0 ? "Field" : sb.ToString();
    }

    // ------------------------------------------------------------------ View models
    public class TableView
    {
        public string ClassName { get; set; } = "";
        public string TableName { get; set; } = "";
        public string TableComment { get; set; } = "";
        public string ModuleName { get; set; } = "";
        public string BusinessName { get; set; } = "";
        public string FunctionName { get; set; } = "";
        public string FunctionNameSql { get; set; } = "";
        public string FormDialogWidth { get; set; } = "600px";
        public string PackageName { get; set; } = "";
        public string Author { get; set; } = "";
        public string GenDate { get; set; } = "";
        public string Permission { get; set; } = "";
        public long ParentMenuId { get; set; }
        public string PkProp { get; set; } = "";
        public string PkField { get; set; } = "";
        public string PkCsType { get; set; } = "";
        public bool PkIsIncrement { get; set; }
        public bool PkIsString { get; set; }
        public List<ColView> Columns { get; set; } = new();
        public string EntityMembers { get; set; } = "";
        public List<ColView> QueryColumns { get; set; } = new();
        public List<ColView> ListColumns { get; set; } = new();
        public List<ColView> FormColumns { get; set; } = new();
        public bool IsSub { get; set; }
        public string SubClassName { get; set; } = "";
        public string SubFunctionName { get; set; } = "";
        public string SubListProp { get; set; } = "";
        public string SubListField { get; set; } = "";
        public string SubPkProp { get; set; } = "";
        public string SubPkField { get; set; } = "";
        public string SubFkProp { get; set; } = "";
        public string SubPkInit { get; set; } = "";
        public List<string> SubCells { get; set; } = new();
        public List<string> SubRequiredChecks { get; set; } = new();
        public bool IsTree { get; set; }
        public List<ColView> TreeListColumns { get; set; } = new();
        public string ParentProp { get; set; } = "";
        public string ParentField { get; set; } = "";
        public string ParentCsType { get; set; } = "";
        public string NameProp { get; set; } = "";
        public string NameField { get; set; } = "";
        public string RootLiteral { get; set; } = "0";
        public string RootJs { get; set; } = "0";
        public string ParentLabel { get; set; } = "";
        public bool HasBetween { get; set; }
        public List<ColView> BetweenColumns { get; set; } = new();
        public string ServiceBetweenDecl { get; set; } = "";
        public string ControllerBetweenDecl { get; set; } = "";
        public string BetweenCallArgs { get; set; } = "";
        public bool HasDict { get; set; }
        public string DictNames { get; set; } = "";
        public string DictArgs { get; set; } = "";
        public int FormColSpan { get; set; }
        public bool HasCheckbox { get; set; }
        public bool HasDateRange { get; set; }
    }

    public class ColView
    {
        private readonly GenTableColumn _c;
        private readonly int _formColSpan;

        public string ColumnName { get; }
        public string PropName { get; }
        public string Field { get; }
        public string CsType { get; }
        public string CsPropType { get; }
        public string Comment { get; }
        public string Label { get; }
        public bool IsPk { get; }
        public bool IsIncrement { get; }
        public bool IsRequired { get; }
        public bool IsInsert { get; }
        public bool IsEdit { get; }
        public bool IsList { get; }
        public bool IsQueryEnabled { get; }
        public string QueryType { get; }
        public string HtmlType { get; }
        public string DictType { get; }
        public bool HasDict => DictType.Length > 0;
        public bool IsString => CsType == "string";
        public bool IsDate => CsType == "DateTime";
        public string Initializer { get; }

        // 片段
        public string FilterCode { get; }
        public string EditAssign { get; }
        public string RequiredCheck { get; }
        public string QueryItem { get; }
        public string FormItem { get; }
        public string TableColumn { get; }
        public string RuleLine { get; }
        public string FormDefault { get; }
        public string QueryInit { get; }
        public string CheckboxLoad { get; }
        public string CheckboxSave { get; }
        public string EntityMember { get; }
        public string SubCell { get; }

        public bool IsTreeParent { get; }
        public bool IsTreeName { get; }

        public ColView(GenTableColumn c, string className, int formColSpan, bool treeParent = false, bool treeName = false)
        {
            IsTreeParent = treeParent;
            IsTreeName = treeName;
            _c = c;
            ColumnName = c.ColumnName!;
            var prop = Pascal(string.IsNullOrWhiteSpace(c.JavaField) ? c.ColumnName! : c.JavaField!);
            if (prop == className) prop += "_";   // 成員名稱不可與所屬類別同名
            PropName = prop;
            Field = JsonNamingPolicy.CamelCase.ConvertName(prop);
            CsType = c.JavaType switch
            {
                "Long" => "long", "Integer" => "int", "Double" => "double", "BigDecimal" => "decimal",
                "Date" => "DateTime", "Boolean" => "bool", _ => "string"
            };
            IsPk = c.IsPk == "1";
            IsIncrement = c.IsIncrement == "1";
            // 非主鍵一律可為 null：實體被當作 [FromQuery] 查詢物件時，未帶條件 = null = 不篩選
            CsPropType = IsPk ? CsType : CsType + "?";
            Initializer = IsPk && CsType == "string" ? " = string.Empty;" : "";
            Comment = OneLine(c.ColumnComment, ColumnName);
            Label = Comment;
            IsRequired = c.IsRequired == "1" && !treeParent;
            IsInsert = c.IsInsert == "1" || treeParent;   // 樹的上級欄位一定要能新增、修改
            IsEdit = c.IsEdit == "1" || treeParent;
            IsList = c.IsList == "1" || treeName;         // 樹名稱欄位一定要出現在列表
            IsQueryEnabled = c.IsQuery == "1";
            QueryType = string.IsNullOrWhiteSpace(c.QueryType) ? "EQ" : c.QueryType;
            HtmlType = string.IsNullOrWhiteSpace(c.HtmlType) ? "input" : c.HtmlType!;
            DictType = c.DictType ?? "";

            _formColSpan = formColSpan;
            EntityMember = BuildEntityMember();
            SubCell = BuildSubCell();
            FilterCode = BuildFilter();
            EditAssign = (!IsPk && IsEdit) ? $"existing.{PropName} = entity.{PropName};" : "";
            RequiredCheck = BuildRequiredCheck();
            QueryItem = BuildQueryItem();
            FormItem = BuildFormItem();
            TableColumn = BuildTableColumn();
            RuleLine = (IsRequired && !IsPk && (IsInsert || IsEdit))
                ? $"{Field}: [{{ required: true, message: \"{Js(Label)}不可為空\", trigger: \"{(HtmlType is "select" or "radio" or "checkbox" or "datetime" ? "change" : "blur")}\" }}],"
                : "";
            FormDefault = (IsPk || IsInsert || IsEdit) ? $"{Field}: {(HtmlType == "checkbox" ? "[]" : "undefined")}," : "";
            QueryInit = (!IsQueryEnabled || IsPk) ? ""
                : (QueryType == "BETWEEN" && !IsString) ? $"begin{PropName}: undefined,\n    end{PropName}: undefined,"
                : $"{Field}: undefined,";
            bool cb = HtmlType == "checkbox" && !IsPk && (IsInsert || IsEdit);
            CheckboxLoad = cb ? $"form.value.{Field} = form.value.{Field} ? String(form.value.{Field}).split(\",\") : []" : "";
            CheckboxSave = cb ? $"data.{Field} = Array.isArray(data.{Field}) ? data.{Field}.join(\",\") : data.{Field}" : "";
        }

        public string XmlComment => Xml(Comment);

        /// <summary>主子表的子表格儲存格：直接在表格內編輯。</summary>
        private string BuildSubCell()
        {
            var lbl = Html(Label);
            string inner = (HasDict && HtmlType is "select" or "radio" or "checkbox")
                ? Wrap($"<el-select v-model=\"scope.row.{Field}\" placeholder=\"請選擇\">", DictOptions(), "</el-select>")
                : IsDate
                    ? $"<el-date-picker clearable v-model=\"scope.row.{Field}\" type=\"date\" value-format=\"YYYY-MM-DD\" placeholder=\"請選擇\" />"
                    : $"<el-input v-model=\"scope.row.{Field}\" placeholder=\"請輸入{lbl}\" />";
            return Wrap($"<el-table-column label=\"{lbl}\" prop=\"{Field}\" min-width=\"150\">", Wrap("<template #default=\"scope\">", inner, "</template>"), "</el-table-column>");
        }

        private string BuildEntityMember()
        {
            var sb = new StringBuilder();
            sb.Append("/// <summary>").Append(Xml(Comment)).Append("</summary>");
            if (IsPk)
            {
                sb.Append("\n[Key]");
                if (!IsIncrement) sb.Append("\n[DatabaseGenerated(DatabaseGeneratedOption.None)]");
            }
            sb.Append($"\n[Column(\"{ColumnName}\")]");
            sb.Append($"\npublic {CsPropType} {PropName} {{ get; set; }}{Initializer}");
            return sb.ToString();
        }

        private string BuildFilter()
        {
            if (!IsQueryEnabled) return "";
            var p = PropName;
            if (IsPk) return $"if (query.{p} != default) q = q.Where(e => e.{p} == query.{p});";
            if (IsString)
            {
                return QueryType switch
                {
                    "LIKE" => $"if (!string.IsNullOrWhiteSpace(query.{p})) q = q.Where(e => e.{p} != null && e.{p}.Contains(query.{p}));",
                    "NE" => $"if (!string.IsNullOrWhiteSpace(query.{p})) q = q.Where(e => e.{p} != query.{p});",
                    _ => $"if (!string.IsNullOrWhiteSpace(query.{p})) q = q.Where(e => e.{p} == query.{p});",
                };
            }
            if (QueryType == "BETWEEN")
                return $"if (begin{p} != null) q = q.Where(e => e.{p} >= begin{p});\nif (end{p} != null) q = q.Where(e => e.{p} <= end{p});";
            var op = CsType == "bool" ? "==" : QueryType switch
            {
                "NE" => "!=", "GT" => ">", "GTE" => ">=", "LT" => "<", "LTE" => "<=", _ => "=="
            };
            return $"if (query.{p} != null) q = q.Where(e => e.{p} {op} query.{p});";
        }

        private string BuildRequiredCheck()
        {
            if (IsPk)
                return IsIncrement ? "" : (IsString
                    ? $"if (string.IsNullOrWhiteSpace(entity.{PropName})) return \"{Cs(Label)}不可為空\";"
                    : "");
            if (!IsRequired || !(IsInsert || IsEdit)) return "";
            var cond = IsString ? $"string.IsNullOrWhiteSpace(entity.{PropName})" : $"entity.{PropName} is null";
            return $"if ({cond}) return \"{Cs(Label)}不可為空\";";
        }

        private string DictOptions() => $"<el-option v-for=\"dict in {DictType}\" :key=\"dict.value\" :label=\"dict.label\" :value=\"dict.value\" />";

        private string BuildQueryItem()
        {
            if (!IsQueryEnabled || IsPk) return "";
            var lbl = Html(Label);
            string inner;
            if (QueryType == "BETWEEN" && !IsString)
            {
                inner = IsDate
                    ? $"<el-date-picker v-model=\"range{PropName}\" value-format=\"YYYY-MM-DD\" type=\"daterange\" range-separator=\"-\" start-placeholder=\"開始日期\" end-placeholder=\"結束日期\" />"
                    : $"<el-input v-model=\"queryParams.begin{PropName}\" placeholder=\"最小值\" clearable style=\"width: 100px\" @keyup.enter=\"handleQuery\" />\n<span>-</span>\n<el-input v-model=\"queryParams.end{PropName}\" placeholder=\"最大值\" clearable style=\"width: 100px\" @keyup.enter=\"handleQuery\" />";
            }
            else if (HasDict && HtmlType is "select" or "radio" or "checkbox")
                inner = Wrap($"<el-select v-model=\"queryParams.{Field}\" placeholder=\"請選擇{lbl}\" clearable style=\"width: 200px\">", DictOptions(), "</el-select>");
            else if (IsDate)
                inner = $"<el-date-picker clearable v-model=\"queryParams.{Field}\" type=\"date\" value-format=\"YYYY-MM-DD\" placeholder=\"請選擇{lbl}\" />";
            else
                inner = $"<el-input v-model=\"queryParams.{Field}\" placeholder=\"請輸入{lbl}\" clearable style=\"width: 200px\" @keyup.enter=\"handleQuery\" />";
            return Wrap($"<el-form-item label=\"{lbl}\" prop=\"{Field}\">", inner, "</el-form-item>");
        }

        private string BuildFormItem()
        {
            if (IsPk || !(IsInsert || IsEdit)) return "";
            var lbl = Html(Label);
            string span = HtmlType is "textarea" or "editor" or "imageUpload" or "fileUpload" ? "24" : _formColSpan.ToString();
            string inner = HtmlType switch
            {
                "textarea" => $"<el-input v-model=\"form.{Field}\" type=\"textarea\" placeholder=\"請輸入內容\" />",
                "select" => HasDict
                    ? Wrap($"<el-select v-model=\"form.{Field}\" placeholder=\"請選擇{lbl}\" style=\"width: 100%\">", DictOptions(), "</el-select>")
                    : $"<el-select v-model=\"form.{Field}\" placeholder=\"請選擇{lbl}\" style=\"width: 100%\" />",
                "radio" => HasDict
                    ? Wrap($"<el-radio-group v-model=\"form.{Field}\">", $"<el-radio v-for=\"dict in {DictType}\" :key=\"dict.value\" :value=\"dict.value\"><span v-text=\"dict.label\" /></el-radio>", "</el-radio-group>")
                    : $"<el-input v-model=\"form.{Field}\" placeholder=\"請輸入{lbl}\" />",
                "checkbox" => HasDict
                    ? Wrap($"<el-checkbox-group v-model=\"form.{Field}\">", $"<el-checkbox v-for=\"dict in {DictType}\" :key=\"dict.value\" :value=\"dict.value\"><span v-text=\"dict.label\" /></el-checkbox>", "</el-checkbox-group>")
                    : $"<el-input v-model=\"form.{Field}\" placeholder=\"請輸入{lbl}\" />",
                "datetime" => $"<el-date-picker clearable v-model=\"form.{Field}\" type=\"date\" value-format=\"YYYY-MM-DD\" placeholder=\"請選擇{lbl}\" style=\"width: 100%\" />",
                "imageUpload" => $"<image-upload v-model=\"form.{Field}\" />",
                "fileUpload" => $"<file-upload v-model=\"form.{Field}\" />",
                "editor" => $"<editor v-model=\"form.{Field}\" :min-height=\"192\" />",
                _ => $"<el-input v-model=\"form.{Field}\" placeholder=\"請輸入{lbl}\" />",
            };
            return Wrap($"<el-col :span=\"{span}\">", Wrap($"<el-form-item label=\"{lbl}\" prop=\"{Field}\">", inner, "</el-form-item>"), "</el-col>");
        }

        private string BuildTableColumn()
        {
            if (!IsList) return "";
            var lbl = Html(Label);
            string Col(string extra, string cell) => Wrap($"<el-table-column label=\"{lbl}\" align=\"center\" prop=\"{Field}\"{extra}>",
                Wrap("<template #default=\"scope\">", cell, "</template>"), "</el-table-column>");
            if (HasDict && HtmlType is "select" or "radio" or "checkbox")
                return Col("", $"<dict-tag :options=\"{DictType}\" :value=\"scope.row.{Field}\" />");
            if (IsDate)
                return Col(" width=\"180\"", $"<span v-text=\"parseTime(scope.row.{Field}, '{{y}}-{{m}}-{{d}}')\" />");
            if (HtmlType == "imageUpload")
                return Col(" width=\"100\"", $"<image-preview :src=\"scope.row.{Field}\" :width=\"50\" :height=\"50\" />");
            return $"<el-table-column label=\"{lbl}\" align=\"center\" prop=\"{Field}\" />";
        }
    }
}
