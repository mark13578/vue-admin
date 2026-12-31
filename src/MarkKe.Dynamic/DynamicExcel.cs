using Microsoft.EntityFrameworkCore;
using System.Globalization;
using System.Net;
using System.Text.Json;
using MiniExcelLibs;
using MarkKe.Common.Exceptions;
using MarkKe.Framework.Security;

namespace MarkKe.Dynamic;

public partial class DynamicService
{
    public const int MaxExportRows = 10000;
    public const int MaxImportRows = 5000;

    private static List<FieldDef> ExcelFields(FormDef def) => def.Fields.Where(f => f.InForm || f.InList).ToList();

    private static void CheckExcel(FormDef def)
    {
        if (def.Kind == FormKinds.Detail) throw new ServiceException("明細表請從主表處理");
        if (def.Kind == FormKinds.Tree) throw new ServiceException("樹表不支援 Excel 匯出入");
    }

    /// <summary>匯出目前搜尋條件下的資料（最多 <see cref="MaxExportRows"/> 筆）。欄位標題用顯示名稱；下拉顯示選項名稱，是／否顯示「是」「否」。</summary>
    public async Task<MemoryStream> ExportAsync(string code, ListQuery q, CancellationToken ct = default)
    {
        var p = await GetAsync(code, ct); CheckExcel(p.Def);
        q.All = false; q.PageNum = 1; q.PageSize = MaxExportRows;
        var (rows, _) = await _store.ListAsync(p.Def, p.Table, q, ct);
        await LabelAsync(p.Def, rows, ct);
        await AttachFilesAsync(p.Def, rows, ct);
        var fields = ExcelFields(p.Def);
        var data = rows.Select(r =>
        {
            var d = new Dictionary<string, object?>();
            foreach (var f in fields) d[f.Label] = IsRef(f) ? r.GetValueOrDefault(f.Name + LabelSuffix) : f.Type == FieldTypes.File ? (r.GetValueOrDefault(f.Name + FilesSuffix) is System.Collections.IEnumerable fl ? string.Join("、", fl.Cast<object>().Select(o => o.GetType().GetProperty("name")!.GetValue(o))) : null) : ToCell(f, r.GetValueOrDefault(f.Name));
            if (!string.IsNullOrWhiteSpace(p.Def.WorkflowCode)) d["簽核狀態"] = r.GetValueOrDefault(SystemColumns.WfStatus);
            return d;
        }).ToList();
        return await Write(data, fields, !string.IsNullOrWhiteSpace(p.Def.WorkflowCode));
    }

    /// <summary>匯入範本：只有標題列（含一列空白）。</summary>
    public async Task<MemoryStream> TemplateAsync(string code, CancellationToken ct = default)
    {
        var p = await GetAsync(code, ct); CheckExcel(p.Def);
        var fields = ExcelFields(p.Def).Where(f => f.InForm && !f.ReadOnly && f.Type is not (FieldTypes.Serial or FieldTypes.File)).ToList();
        var row = fields.ToDictionary(f => f.Label, _ => (object?)null);
        return await Write([row], fields, false);
    }

    private static async Task<MemoryStream> Write(List<Dictionary<string, object?>> data, List<FieldDef> fields, bool wf)
    {
        var ms = new MemoryStream();
        if (data.Count == 0)
        {
            var empty = fields.ToDictionary(f => f.Label, _ => (object?)null);
            if (wf) empty["簽核狀態"] = null;
            data = [empty];
        }
        await ms.SaveAsAsync(data);
        ms.Position = 0;
        return ms;
    }

    private static object? ToCell(FieldDef f, object? v)
    {
        if (v is null) return null;
        return f.Type switch
        {
            "bool" => v is true ? "是" : "否",
            "select" => f.Options.FirstOrDefault(o => o.Value == Convert.ToString(v, CultureInfo.InvariantCulture))?.Label ?? v,
            _ => v
        };
    }

    public record ImportResult(int Added, int Updated, List<string> Errors);

    /// <summary>
    /// 匯入。標題列要與顯示名稱一致（先下載範本）。逐列處理，錯的列略過並回報行號。
    /// <paramref name="updateSupport"/> 為 true 時，若有「唯一」欄位且值已存在，就更新那一筆，否則新增。
    /// </summary>
    public async Task<ImportResult> ImportAsync(string code, Stream file, bool updateSupport, LoginUser? user, CancellationToken ct = default)
    {
        var p = await GetAsync(code, ct); CheckExcel(p.Def);
        var fields = ExcelFields(p.Def).Where(f => f.InForm && !f.ReadOnly && f.Type is not (FieldTypes.Serial or FieldTypes.File)).ToList();
        var uniq = updateSupport ? fields.FirstOrDefault(f => f.Unique) : null;
        if (updateSupport && uniq is null) throw new ServiceException("這張表單沒有「唯一」欄位，無法依既有資料更新");

        var rows = new List<IDictionary<string, object?>>();
        try { foreach (var r in file.Query(useHeaderRow: true)) rows.Add((IDictionary<string, object?>)r); }
        catch (Exception e) when (e is not ServiceException) { throw new ServiceException("無法讀取檔案，請確認是 Excel（.xlsx）檔：" + e.Message); }
        if (rows.Count == 0) throw new ServiceException("檔案沒有資料");
        if (rows.Count > MaxImportRows) throw new ServiceException($"一次最多匯入 {MaxImportRows} 列");
        var headers = rows[0].Keys.ToHashSet();
        var missing = fields.Where(f => f.Required && !headers.Contains(f.Label)).Select(f => f.Label).ToList();
        if (missing.Count > 0) throw new ServiceException("找不到必填欄位的標題：" + string.Join("、", missing) + "（請用範本）");

        int added = 0, updated = 0; var errors = new List<string>();
        for (var i = 0; i < rows.Count; i++)
        {
            var line = i + 2;
            var r = rows[i];
            var body = new Dictionary<string, object?>();
            foreach (var f in fields)
                if (r.TryGetValue(f.Label, out var cell) && cell is not null && !(cell is string s0 && s0.Length == 0)) body[f.Name] = FromCell(f, cell);
            if (body.Count == 0) continue;                                   // 空白列
            try
            {
                await ResolveRefsAsync(fields, body, ct);
                long? id = null;
                if (uniq is not null && body.TryGetValue(uniq.Name, out var key) && key is not null)
                    id = await _store.FindIdAsync(p.Table, uniq.Name, Values.Coerce(uniq, key), ct);
                var json = JsonSerializer.SerializeToElement(body);
                await SaveAsync(code, id, json, user, ct);
                if (id is null) added++; else updated++;
            }
            catch (ServiceException e) { errors.Add($"第 {line} 列：{e.Message}"); }
        }
        return new(added, updated, errors);
    }

    /// <summary>Excel 填的是人看得懂的文字：字典標籤、使用者帳號（或暱稱）、部門名稱，轉成存的值。</summary>
    private async Task ResolveRefsAsync(List<FieldDef> fields, Dictionary<string, object?> body, CancellationToken ct)
    {
        foreach (var f in fields.Where(IsRef))
        {
            if (!body.TryGetValue(f.Name, out var cell) || cell is null) continue;
            var text = Convert.ToString(cell, CultureInfo.InvariantCulture)!.Trim();
            if (f.Type == FieldTypes.Dict)
                body[f.Name] = (await _core.SysDictData.AsNoTracking().Where(d => d.DictType == f.DictType && (d.DictLabel == text || d.DictValue == text)).Select(d => d.DictValue).FirstOrDefaultAsync(ct)) ?? throw new ServiceException($"「{f.Label}」找不到「{text}」");
            else if (f.Type == FieldTypes.User)
            {
                var ids = await _core.SysUsers.AsNoTracking().Where(u => u.DelFlag == "0" && (u.UserName == text || u.NickName == text)).Select(u => u.UserId).Take(2).ToListAsync(ct);
                body[f.Name] = ids.Count == 1 ? ids[0] : throw new ServiceException(ids.Count == 0 ? $"「{f.Label}」找不到使用者「{text}」" : $"「{f.Label}」有多位使用者叫「{text}」，請改填帳號");
            }
            else
            {
                var ids = await _core.SysDepts.AsNoTracking().Where(d => d.DelFlag == "0" && d.DeptName == text).Select(d => d.DeptId).Take(2).ToListAsync(ct);
                body[f.Name] = ids.Count == 1 ? ids[0] : throw new ServiceException(ids.Count == 0 ? $"「{f.Label}」找不到部門「{text}」" : $"「{f.Label}」有多個部門叫「{text}」");
            }
        }
    }

    private static object? FromCell(FieldDef f, object cell)
    {
        switch (f.Type)
        {
            case "date": return cell is DateTime d ? d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : cell;
            case "datetime": return cell is DateTime t ? t.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) : cell;
            case "bool":
                var s = Convert.ToString(cell, CultureInfo.InvariantCulture)?.Trim();
                return s is "是" or "1" or "true" or "True" or "TRUE" or "Y" or "y" ? true : s is "否" or "0" or "false" or "False" or "FALSE" or "N" or "n" ? false : cell;
            case "select":
                var text = Convert.ToString(cell, CultureInfo.InvariantCulture)?.Trim();
                return f.Options.FirstOrDefault(o => o.Label == text)?.Value ?? text;
            case "dict": case "user": case "dept": return Convert.ToString(cell, CultureInfo.InvariantCulture);
            case "string": case "text": return Convert.ToString(cell, CultureInfo.InvariantCulture);
            default: return cell;
        }
    }

    public static string ImportMessage(ImportResult r)
    {
        var msg = $"匯入完成：新增 {r.Added} 筆，更新 {r.Updated} 筆，失敗 {r.Errors.Count} 筆。";
        if (r.Errors.Count > 0) msg += "<br/>" + string.Join("<br/>", r.Errors.Take(50).Select(WebUtility.HtmlEncode)) + (r.Errors.Count > 50 ? "<br/>…（只列出前 50 筆）" : "");
        return msg;
    }
}
