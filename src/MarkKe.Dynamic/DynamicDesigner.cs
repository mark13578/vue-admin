using Microsoft.EntityFrameworkCore;
using MarkKe.Common.Exceptions;
using MarkKe.Data;
using MarkKe.Framework.Extensions;

namespace MarkKe.Dynamic;

/// <summary>表單設計的管理：儲存草稿、發布（建立資料表與選單）、刪除。</summary>
public class DynamicDesigner
{
    private readonly DynamicDbContext _db;
    private readonly DynamicStore _store;
    private readonly MarkKeDbContext _core;

    public DynamicDesigner(DynamicDbContext db, DynamicStore store, MarkKeDbContext core) { _db = db; _store = store; _core = core; }

    public async Task<DynForm> SaveDraftAsync(FormDef def, string? by, CancellationToken ct = default)
    {
        def.Code = (def.Code ?? "").Trim(); def.Name = (def.Name ?? "").Trim();
        if (!FormDef.IsValidName(def.Code)) throw new ServiceException("表單代碼必填：小寫英文開頭，只能用小寫英數字與底線，最長 30 字");
        if (def.Name.Length is 0 or > 100) throw new ServiceException("表單名稱必填，最長 100 字");
        if (!FormKinds.All.Contains(def.Kind)) throw new ServiceException("表單種類不正確");
        var f = await _db.Forms.FirstOrDefaultAsync(x => x.Code == def.Code, ct);
        if (f is null)
        {
            f = new DynForm { Code = def.Code, CreateBy = by, TableName = FormDef.TableName(_db.CurrentTenantId, def.Code) };
            _db.Forms.Add(f);
        }
        else if (f.Status == "1" && f.PublishedJson is not null && FormDef.Parse(f.PublishedJson).Kind != def.Kind) throw new ServiceException("已發布的表單不能更改種類");
        f.Name = def.Name; f.Kind = def.Kind; f.ParentCode = def.ParentCode; f.DraftJson = def.ToJson(); f.UpdateTime = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);
        return f;
    }

    /// <summary>完整檢查（含與上次發布的相容性），回傳問題清單。</summary>
    public async Task<List<string>> CheckAsync(FormDef def, DynForm? existing, CancellationToken ct = default)
    {
        var parents = await _db.Forms.AsNoTracking().Where(x => x.Status == "1" && x.PublishedJson != null).ToListAsync(ct);
        var errs = def.Validate(code => parents.Where(p => p.Code == code).Select(p => FormDef.Parse(p.PublishedJson!)).FirstOrDefault());
        if (existing?.PublishedJson is { } pj)
        {
            var old = FormDef.Parse(pj);
            foreach (var of in old.Fields)
                if (def.Field(of.Name) is { } nf && nf.Type != of.Type) errs.Add($"欄位「{of.Label}」已發布過，不能更改型別（{of.Type} → {nf.Type}）；請新增一個欄位");
            if (old.Kind != def.Kind) errs.Add("已發布的表單不能更改種類");
        }
        if (!string.IsNullOrWhiteSpace(def.WorkflowCode)) { /* 流程是否存在由簽核模組在送簽時檢查；這裡只記代碼 */ }
        return errs;
    }

    /// <summary>發布草稿：通過檢查後建立／補齊資料表，建立選單，設計生效。</summary>
    public async Task PublishAsync(long formId, CancellationToken ct = default)
    {
        var f = await _db.Forms.FirstOrDefaultAsync(x => x.FormId == formId, ct) ?? throw new ServiceException("表單不存在");
        var def = FormDef.Parse(f.DraftJson);
        var errs = await CheckAsync(def, f, ct);
        if (errs.Count > 0) throw new ServiceException("設計有問題，無法發布：" + string.Join("；", errs));

        if (def.MenuParentId is { } mp && def.Kind != FormKinds.Detail && !await _core.SysMenus.AnyAsync(m => m.MenuId == mp && m.MenuType == "M", ct))
            throw new ServiceException("選定的選單目錄不存在或不是目錄，請重新選擇");
        var previous = f.PublishedJson is null ? null : FormDef.Parse(f.PublishedJson);
        await _store.EnsureTableAsync(def, f.TableName, ct);
        f.PublishedJson = def.ToJson(); f.Status = "1"; f.PublishTime = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);
        await DynamicMenus.EnsureAsync(_core, def, previous, ct);
    }

    /// <summary>刪除表單設計。已發布的預設保留資料表（資料不會不見）；<paramref name="dropData"/> 為 true 才一併刪除資料表。</summary>
    public async Task DeleteAsync(long formId, bool dropData, CancellationToken ct = default)
    {
        var f = await _db.Forms.FirstOrDefaultAsync(x => x.FormId == formId, ct) ?? throw new ServiceException("表單不存在");
        if (await _db.Forms.AnyAsync(x => x.ParentCode == f.Code, ct)) throw new ServiceException("這張主表還有明細表，請先刪除明細表");
        if (f.Status == "1")
        {
            if (dropData) await _store.DropTableAsync(f.TableName, ct);
            await DynamicMenus.RemoveAsync(_core, f.Code, ct);
        }
        _db.Forms.Remove(f);
        await _db.SaveChangesAsync(ct);
    }
}

public static class DynamicMenus
{
    public const string DirectoryPath = "dynamic";

    private static async Task<long> DirectoryIdAsync(MarkKeDbContext core, CancellationToken ct)
        => await core.SysMenus.Where(m => m.ParentId == 0 && m.MenuType == "M" && m.Path == DirectoryPath).Select(m => m.MenuId).FirstOrDefaultAsync(ct);

    /// <summary>目錄清單（含階層路徑名稱），供設計器選擇選單掛載位置。</summary>
    public static async Task<List<object>> DirectoriesAsync(MarkKeDbContext core, CancellationToken ct)
    {
        var all = await core.SysMenus.AsNoTracking().Where(m => m.MenuType == "M" && m.Status == "0").OrderBy(m => m.ParentId).ThenBy(m => m.OrderNum).Select(m => new { m.MenuId, m.MenuName, m.ParentId }).ToListAsync(ct);
        var byId = all.ToDictionary(m => m.MenuId);
        string Path(long id, int depth = 0) => byId.TryGetValue(id, out var m) && depth < 8 ? (m.ParentId != 0 && byId.ContainsKey(m.ParentId) ? Path(m.ParentId, depth + 1) + " / " : "") + m.MenuName : "";
        return all.Select(m => (object)new { id = m.MenuId, name = Path(m.MenuId) }).OrderBy(x => ((dynamic)x).name).ToList();
    }

    public static async Task EnsureAsync(MarkKeDbContext core, FormDef def, FormDef? previous, CancellationToken ct)
    {
        if (def.Kind == FormKinds.Detail) return;                 // 明細表沒有自己的頁面，跟著主表
        var dir = def.MenuParentId ?? await DirectoryIdAsync(core, ct);
        if (dir == 0) return;
        var p = $"dyn:{def.Code}:";
        // 已發布過、且掛載目錄有改：把頁面選單搬到新目錄（按鈕跟著頁面走）；沒改就不動，保留管理員在選單管理的調整
        if (previous is not null && previous.MenuParentId != def.MenuParentId)
        {
            var page = await core.SysMenus.FirstOrDefaultAsync(m => m.MenuType == "C" && m.Perms == p + "list", ct);
            if (page is not null && page.ParentId != dir) { page.ParentId = dir; await core.SaveChangesAsync(ct); }
        }
        var buttons = new List<ExtensionMenu>
        {
            new() { Name = "新增", Type = "F", Perms = p + "add", Order = 1 }, new() { Name = "修改", Type = "F", Perms = p + "edit", Order = 2 },
            new() { Name = "刪除", Type = "F", Perms = p + "remove", Order = 3 }, new() { Name = "匯出", Type = "F", Perms = p + "export", Order = 4 },
            new() { Name = "匯入", Type = "F", Perms = p + "import", Order = 5 }
        };
        if (!string.IsNullOrWhiteSpace(def.WorkflowCode)) buttons.Add(new() { Name = "送簽", Type = "F", Perms = p + "submit", Order = 6 });
        buttons.Add(new() { Name = "自訂動作", Type = "F", Perms = p + "action", Order = 7 });
        await ExtensionMenus.EnsureAsync(core, dir,
        [
            new ExtensionMenu { Name = def.Name, Type = "C", Path = "f-" + def.Code.Replace('_', '-'), Component = "dynamic/page", Perms = p + "list", Icon = string.IsNullOrWhiteSpace(def.Icon) ? "form" : def.Icon, Order = 10,
                                Query = "{\"code\":\"" + def.Code + "\"}", Children = buttons }
        ], ct);
    }

    public static async Task RemoveAsync(MarkKeDbContext core, string code, CancellationToken ct)
    {
        var prefix = $"dyn:{code}:";
        var ids = await core.SysMenus.Where(m => m.Perms != null && m.Perms.StartsWith(prefix)).Select(m => m.MenuId).ToListAsync(ct);
        if (ids.Count == 0) return;
        core.SysRoleMenus.RemoveRange(await core.SysRoleMenus.Where(rm => ids.Contains(rm.MenuId)).ToListAsync(ct));
        core.SysMenus.RemoveRange(await core.SysMenus.Where(m => ids.Contains(m.MenuId)).ToListAsync(ct));
        await core.SaveChangesAsync(ct);
    }
}
