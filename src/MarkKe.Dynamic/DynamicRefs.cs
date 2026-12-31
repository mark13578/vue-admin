using Microsoft.EntityFrameworkCore;
using MarkKe.Common.Exceptions;

namespace MarkKe.Dynamic;

/// <summary>關聯欄位：字典（dict）、使用者（user）、部門（dept）。資料存編號／字典值，列表與詳情另帶 <c>欄位名__label</c> 顯示文字。</summary>
public partial class DynamicService
{
    public const string LabelSuffix = "__label";
    private static bool IsRef(FieldDef f) => f.Type is FieldTypes.Dict or FieldTypes.User or FieldTypes.Dept;

    /// <summary>在每列加上 <c>欄位名__label</c>（字典標籤、使用者暱稱、部門名稱）。</summary>
    public async Task LabelAsync(FormDef def, IList<Dictionary<string, object?>> rows, CancellationToken ct = default)
    {
        if (rows.Count == 0) return;
        foreach (var f in def.Fields.Where(IsRef))
        {
            var raw = rows.Select(r => r.GetValueOrDefault(f.Name)).Where(v => v is not null).Distinct().ToList();
            if (raw.Count == 0) continue;
            Dictionary<string, string> map;
            if (f.Type == FieldTypes.Dict)
            {
                var vals = raw.Select(v => Convert.ToString(v)!).ToList();
                map = (await _core.SysDictData.AsNoTracking().Where(d => d.DictType == f.DictType && vals.Contains(d.DictValue)).ToListAsync(ct))
                    .GroupBy(d => d.DictValue).ToDictionary(g => g.Key, g => g.First().DictLabel);
            }
            else
            {
                var ids = raw.Select(Convert.ToInt64).ToList();
                map = f.Type == FieldTypes.User
                    ? (await _core.SysUsers.AsNoTracking().Where(u => ids.Contains(u.UserId)).Select(u => new { u.UserId, u.NickName, u.UserName }).ToListAsync(ct)).ToDictionary(u => u.UserId.ToString(), u => string.IsNullOrEmpty(u.NickName) ? u.UserName : u.NickName)
                    : (await _core.SysDepts.AsNoTracking().Where(d => ids.Contains(d.DeptId)).Select(d => new { d.DeptId, d.DeptName }).ToListAsync(ct)).ToDictionary(d => d.DeptId.ToString(), d => d.DeptName);
            }
            foreach (var r in rows)
                if (r.GetValueOrDefault(f.Name) is { } v) r[f.Name + LabelSuffix] = map.GetValueOrDefault(Convert.ToString(v)!) ?? Convert.ToString(v);
        }
    }

    /// <summary>檢查關聯值存在：字典值要在該字典類型裡、使用者與部門要存在。</summary>
    private async Task CheckRefsAsync(FormDef def, IDictionary<string, object?> values, CancellationToken ct)
    {
        foreach (var f in def.Fields.Where(IsRef))
        {
            if (!values.TryGetValue(f.Name, out var v) || v is null) continue;
            bool ok = f.Type switch
            {
                FieldTypes.Dict => await _core.SysDictData.AnyAsync(d => d.DictType == f.DictType && d.DictValue == (string)v, ct),
                FieldTypes.User => await _core.SysUsers.AnyAsync(u => u.UserId == (long)v, ct),
                _ => await _core.SysDepts.AnyAsync(d => d.DeptId == (long)v, ct)
            };
            if (!ok) throw new ServiceException($"「{f.Label}」選的{(f.Type == FieldTypes.Dict ? "字典值" : f.Type == FieldTypes.User ? "使用者" : "部門")}不存在");
        }
    }

    // ---------------- 選項（給頁面的下拉用）
    public async Task<List<OptionDef>> DictOptionsAsync(string dictType, CancellationToken ct = default)
        => (await _core.SysDictData.AsNoTracking().Where(d => d.DictType == dictType && d.Status == "0").OrderBy(d => d.DictSort).ToListAsync(ct)).Select(d => new OptionDef { Value = d.DictValue, Label = d.DictLabel }).ToList();

    public async Task<List<object>> UserOptionsAsync(string? keyword, int limit, CancellationToken ct = default)
    {
        var q = _core.SysUsers.AsNoTracking().Where(u => u.DelFlag == "0" && u.Status == "0");
        if (!string.IsNullOrWhiteSpace(keyword)) q = q.Where(u => u.UserName.Contains(keyword) || u.NickName.Contains(keyword));
        return (await q.OrderBy(u => u.UserId).Take(Math.Clamp(limit, 1, 100)).Select(u => new { id = u.UserId, name = u.NickName, account = u.UserName }).ToListAsync(ct)).Cast<object>().ToList();
    }

    public async Task<List<object>> DeptOptionsAsync(CancellationToken ct = default)
        => (await _core.SysDepts.AsNoTracking().Where(d => d.DelFlag == "0" && d.Status == "0").OrderBy(d => d.ParentId).ThenBy(d => d.OrderNum).Select(d => new { id = d.DeptId, parentId = d.ParentId, name = d.DeptName }).ToListAsync(ct)).Cast<object>().ToList();
}
