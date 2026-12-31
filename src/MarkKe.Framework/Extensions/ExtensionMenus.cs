using Microsoft.EntityFrameworkCore;
using MarkKe.Common.Abstractions;
using MarkKe.Data;
using MarkKe.Data.Entities;

namespace MarkKe.Framework.Extensions;

/// <summary>模組要加入的選單節點（目錄 M、頁面 C、按鈕 F）。</summary>
public sealed class ExtensionMenu
{
    public string Name { get; init; } = "";
    /// <summary>M 目錄、C 頁面、F 按鈕。</summary>
    public string Type { get; init; } = "C";
    /// <summary>路由路徑（目錄與頁面要填；按鈕留空）。</summary>
    public string Path { get; init; } = "";
    /// <summary>前端元件路徑，相對於 <c>ui/src/views/</c>，不含 .vue，例如 <c>custom/crm/customer/index</c>。只有頁面需要。</summary>
    public string? Component { get; init; }
    /// <summary>權限字串，例如 <c>crm:customer:list</c>。頁面與按鈕要填。</summary>
    public string? Perms { get; init; }
    public string Icon { get; init; } = "#";
    /// <summary>路由參數（JSON 字串，例如 <c>{"code":"order"}</c>），頁面元件用 <c>route.query</c> 讀取。多個選單共用同一個元件時用。</summary>
    public string? Query { get; init; }
    public int Order { get; init; } = 1;
    public List<ExtensionMenu> Children { get; init; } = new();
}

public static class ExtensionMenus
{
    /// <summary>
    /// 確保選單存在（已存在的不會被覆寫，管理員改過的名稱與排序會保留）。
    /// <paramref name="parentMenuId"/>：0 = 最上層；也可填現有目錄，例如 1 = 系統管理、2 = 系統監控。
    /// 新增的選單會授權給各租戶的「租戶管理員」角色（平台專用的權限前綴除外，那些只有預設租戶能用）。
    /// 回傳這次新增的選單數。
    /// </summary>
    public static async Task<int> EnsureAsync(MarkKeDbContext db, long parentMenuId, IEnumerable<ExtensionMenu> menus, CancellationToken ct = default)
    {
        if (parentMenuId != 0 && !await db.SysMenus.AnyAsync(m => m.MenuId == parentMenuId, ct))
            throw new InvalidOperationException($"找不到上層選單 {parentMenuId}。");

        var added = new List<SysMenu>();
        foreach (var node in menus) await EnsureNodeAsync(db, parentMenuId, node, added, ct);
        if (added.Count == 0) return 0;

        var roleIds = await db.SysRoles.IgnoreQueryFilters().Where(r => r.RoleKey == "tenantadmin").Select(r => r.RoleId).ToListAsync(ct);
        foreach (var roleId in roleIds)
            foreach (var m in added.Where(m => !TenantMenuPolicy.IsPlatformOnly(m.MenuId, m.Perms)))
                db.SysRoleMenus.Add(new SysRoleMenu { RoleId = roleId, MenuId = m.MenuId });
        await db.SaveChangesAsync(ct);
        return added.Count;
    }

    private static async Task EnsureNodeAsync(MarkKeDbContext db, long parentId, ExtensionMenu node, List<SysMenu> added, CancellationToken ct)
    {
        if (node.Type is not ("M" or "C" or "F")) throw new ArgumentException($"選單「{node.Name}」的類型必須是 M、C 或 F。");
        if (node.Type != "M" && string.IsNullOrWhiteSpace(node.Perms)) throw new ArgumentException($"選單「{node.Name}」需要填權限字串。");
        if (node.Type != "F" && string.IsNullOrWhiteSpace(node.Path)) throw new ArgumentException($"選單「{node.Name}」需要填路由路徑。");

        // 以「上層 + 類型 + 權限字串（沒有則用路徑）」判斷是否已存在
        var perms = node.Perms ?? "";
        var existing = await db.SysMenus.FirstOrDefaultAsync(m =>
            m.ParentId == parentId && m.MenuType == node.Type &&
            (node.Type == "M" ? m.Path == node.Path : (m.Perms ?? "") == perms), ct);

        long id;
        if (existing is not null) id = existing.MenuId;
        else
        {
            var menu = new SysMenu
            {
                MenuName = node.Name, ParentId = parentId, OrderNum = node.Order, Path = node.Path, Component = node.Component ?? "",
                Query = node.Query ?? "", RouteName = "", IsFrame = 1, IsCache = 0, MenuType = node.Type, Visible = "0", Status = "0",
                Perms = perms, Icon = node.Icon, CreateBy = "extension", CreateTime = DateTime.UtcNow, Remark = ""
            };
            db.SysMenus.Add(menu);
            await db.SaveChangesAsync(ct);           // 取得資料庫產生的編號，子節點才有上層可掛
            added.Add(menu);
            id = menu.MenuId;
        }
        foreach (var child in node.Children) await EnsureNodeAsync(db, id, child, added, ct);
    }
}
