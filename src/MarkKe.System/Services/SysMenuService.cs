using Microsoft.EntityFrameworkCore;
using MarkKe.Common.Abstractions;
using MarkKe.Common.Constants;
using MarkKe.Common.Exceptions;
using MarkKe.Common.Utils;
using MarkKe.Data;
using MarkKe.Data.Entities;

namespace MarkKe.System.Services;

public class RouterVo
{
    public string Name { get; set; } = string.Empty;
    public string Path { get; set; } = string.Empty;
    public bool Hidden { get; set; }
    public string? Redirect { get; set; }
    public string? Component { get; set; }
    public string? Query { get; set; }
    public bool? AlwaysShow { get; set; }
    public MetaVo? Meta { get; set; }
    public List<RouterVo>? Children { get; set; }
}

public class MetaVo
{
    public string Title { get; set; } = string.Empty;
    public string Icon { get; set; } = string.Empty;
    public bool NoCache { get; set; }
    public string? Link { get; set; }
}

public class TreeSelectVo
{
    public long Id { get; set; }
    public string Label { get; set; } = string.Empty;
    public bool? Disabled { get; set; }
    public List<TreeSelectVo>? Children { get; set; }
}

public class SysMenuService
{
    private readonly MarkKeDbContext _db;

    public SysMenuService(MarkKeDbContext db) => _db = db;

    /// <summary>批次更新排序：ids 與 orderNums 依位置一一對應。</summary>
    public async Task<int> UpdateSortAsync(long[] ids, int[] orderNums)
    {
        if (ids.Length != orderNums.Length) throw new ServiceException("排序參數數量不一致");
        var map = ids.Zip(orderNums).ToDictionary(x => x.First, x => x.Second);
        var items = await _db.SysMenus.Where(x => ids.Contains(x.MenuId)).ToListAsync();
        foreach (var it in items) { it.OrderNum = map[it.MenuId]; it.UpdateTime = DateTime.UtcNow; }
        return await _db.SaveChangesAsync();
    }

    public async Task<List<SysMenu>> SelectMenuListAsync(SysMenu query, long userId)
    {
        IQueryable<SysMenu> q = _db.SysMenus.AsNoTracking();
        if (!SecurityUtils.IsAdmin(userId))
        {
            var menuIds = from rm in _db.SysRoleMenus
                          join ur in _db.SysUserRoles on rm.RoleId equals ur.RoleId
                          where ur.UserId == userId
                          select rm.MenuId;
            q = q.Where(m => menuIds.Contains(m.MenuId));
        }
        if (!string.IsNullOrWhiteSpace(query.MenuName))
            q = q.Where(m => m.MenuName.Contains(query.MenuName));
        if (!string.IsNullOrWhiteSpace(query.Visible))
            q = q.Where(m => m.Visible == query.Visible);
        if (!string.IsNullOrWhiteSpace(query.Status))
            q = q.Where(m => m.Status == query.Status);

        var list = await q.OrderBy(m => m.ParentId).ThenBy(m => m.OrderNum).ToListAsync();
        return HideFromRestrictedTenant(list);
    }

    /// <summary>其他租戶看不到、也選不到平台層級的選單（伺服器端權限另有 <see cref="TenantMenuPolicy"/> 把關）。</summary>
    private List<SysMenu> HideFromRestrictedTenant(List<SysMenu> menus)
        => TenantMenuPolicy.IsRestricted(_db.CurrentTenantId)
            ? menus.Where(m => !TenantMenuPolicy.IsPlatformOnly(m.MenuId, m.Perms)).ToList()
            : menus;

    public async Task<List<SysMenu>> SelectMenuTreeByUserIdAsync(long userId)
    {
        List<SysMenu> menus;
        if (SecurityUtils.IsAdmin(userId))
        {
            menus = await _db.SysMenus.AsNoTracking()
                .Where(m => (m.MenuType == MarkKeConstants.TypeDir || m.MenuType == MarkKeConstants.TypeMenu)
                            && m.Status == MarkKeConstants.Normal)
                .OrderBy(m => m.ParentId).ThenBy(m => m.OrderNum)
                .ToListAsync();
        }
        else
        {
            menus = await (from m in _db.SysMenus.AsNoTracking()
                           join rm in _db.SysRoleMenus on m.MenuId equals rm.MenuId
                           join ur in _db.SysUserRoles on rm.RoleId equals ur.RoleId
                           join r in _db.SysRoles on ur.RoleId equals r.RoleId
                           where ur.UserId == userId
                                 && (m.MenuType == MarkKeConstants.TypeDir || m.MenuType == MarkKeConstants.TypeMenu)
                                 && m.Status == MarkKeConstants.Normal
                                 && r.Status == MarkKeConstants.Normal
                                 && r.DelFlag == MarkKeConstants.DelFlagExist
                           orderby m.ParentId, m.OrderNum
                           select m).Distinct().ToListAsync();
            menus = HideFromRestrictedTenant(menus);
        }

        return BuildMenuTree(menus, 0);
    }

    public List<RouterVo> BuildRouters(List<SysMenu> menus)
    {
        var routers = new List<RouterVo>();
        foreach (var menu in menus)
        {
            var router = new RouterVo
            {
                Hidden = menu.Visible == "1",
                Name = GetRouteName(menu),
                Path = GetRouterPath(menu),
                Component = GetComponent(menu),
                Query = menu.Query,
                Meta = new MetaVo
                {
                    Title = menu.MenuName,
                    Icon = menu.Icon,
                    NoCache = menu.IsCache == 1,
                    Link = IsHttp(menu.Path) ? menu.Path : null
                }
            };

            if (menu.Children.Count > 0 && menu.MenuType == MarkKeConstants.TypeDir)
            {
                router.AlwaysShow = true;
                router.Redirect = "noRedirect";
                router.Children = BuildRouters(menu.Children);
            }
            else if (IsMenuFrame(menu))
            {
                router.Meta = null;
                var childrenList = new List<RouterVo>
                {
                    new()
                    {
                        Path = menu.Path,
                        Component = menu.Component,
                        Name = GetRouteName(menu.RouteName, menu.Path),
                        Meta = new MetaVo { Title = menu.MenuName, Icon = menu.Icon, NoCache = menu.IsCache == 1, Link = IsHttp(menu.Path) ? menu.Path : null },
                        Query = menu.Query
                    }
                };
                router.Children = childrenList;
            }
            else if (menu.ParentId == 0 && IsInnerLink(menu))
            {
                router.Meta = new MetaVo { Title = menu.MenuName, Icon = menu.Icon };
                router.Path = "/";
                var routerPath = InnerLinkReplaceEach(menu.Path);
                router.Children =
                [
                    new()
                    {
                        Path = routerPath,
                        Component = MarkKeConstants.InnerLink,
                        Name = GetRouteName(menu.RouteName, routerPath),
                        Meta = new MetaVo { Title = menu.MenuName, Icon = menu.Icon, Link = menu.Path }
                    }
                ];
            }

            routers.Add(router);
        }
        return routers;
    }

    public List<TreeSelectVo> BuildMenuTreeSelect(List<SysMenu> menus)
    {
        var tree = BuildMenuTree(menus, 0);
        return tree.Select(ToTreeSelect).ToList();
    }

    private static TreeSelectVo ToTreeSelect(SysMenu menu) => new()
    {
        Id = menu.MenuId,
        Label = menu.MenuName,
        Children = menu.Children.Count > 0 ? menu.Children.Select(ToTreeSelect).ToList() : null
    };

    public static List<SysMenu> BuildMenuTree(List<SysMenu> menus, long parentId)
    {
        var result = new List<SysMenu>();
        foreach (var menu in menus.Where(m => m.ParentId == parentId))
        {
            menu.Children = BuildMenuTree(menus, menu.MenuId);
            result.Add(menu);
        }
        return result;
    }

    public async Task<List<long>> SelectMenuListByRoleIdAsync(long roleId)
    {
        var role = await _db.SysRoles.AsNoTracking().FirstOrDefaultAsync(r => r.RoleId == roleId);
        var menuIds = await _db.SysRoleMenus.Where(rm => rm.RoleId == roleId).Select(rm => rm.MenuId).ToListAsync();
        if (role is not null && role.MenuCheckStrictly && menuIds.Count > 0)
        {
            var parentIds = await _db.SysMenus.Where(m => menuIds.Contains(m.MenuId)).Select(m => m.ParentId).Distinct().ToListAsync();
            menuIds = menuIds.Where(id => !parentIds.Contains(id)).ToList();
        }
        return menuIds;
    }

    public async Task<SysMenu?> SelectMenuByIdAsync(long menuId)
        => await _db.SysMenus.AsNoTracking().FirstOrDefaultAsync(m => m.MenuId == menuId);

    public async Task<bool> CheckMenuNameUniqueAsync(SysMenu menu)
        => !await _db.SysMenus.AnyAsync(m => m.MenuName == menu.MenuName && m.ParentId == menu.ParentId && m.MenuId != menu.MenuId);

    public async Task<bool> HasChildByMenuIdAsync(long menuId)
        => await _db.SysMenus.AnyAsync(m => m.ParentId == menuId);

    public async Task<bool> CheckMenuExistRoleAsync(long menuId)
        => await _db.SysRoleMenus.AnyAsync(rm => rm.MenuId == menuId);

    public async Task<int> InsertMenuAsync(SysMenu menu)
    {
        menu.CreateTime = DateTime.UtcNow;
        _db.SysMenus.Add(menu);
        return await _db.SaveChangesAsync();
    }

    public async Task<int> UpdateMenuAsync(SysMenu menu)
    {
        var existing = await _db.SysMenus.FirstOrDefaultAsync(m => m.MenuId == menu.MenuId);
        if (existing is null) return 0;

        existing.ParentId = menu.ParentId;
        existing.MenuName = menu.MenuName;
        existing.OrderNum = menu.OrderNum;
        existing.Path = menu.Path;
        existing.Component = menu.Component;
        existing.Query = menu.Query;
        existing.RouteName = menu.RouteName;
        existing.IsFrame = menu.IsFrame;
        existing.IsCache = menu.IsCache;
        existing.MenuType = menu.MenuType;
        existing.Visible = menu.Visible;
        existing.Status = menu.Status;
        existing.Perms = menu.Perms;
        existing.Icon = menu.Icon;
        existing.UpdateBy = menu.UpdateBy;
        existing.UpdateTime = DateTime.UtcNow;
        return await _db.SaveChangesAsync();
    }

    public async Task<int> DeleteMenuByIdAsync(long menuId)
    {
        var existing = await _db.SysMenus.FirstOrDefaultAsync(m => m.MenuId == menuId);
        if (existing is null) return 0;
        _db.SysMenus.Remove(existing);
        return await _db.SaveChangesAsync();
    }

    private static string GetRouteName(SysMenu menu)
    {
        if (IsMenuFrame(menu)) return string.Empty;
        return GetRouteName(menu.RouteName, menu.Path);
    }

    private static string GetRouteName(string? name, string path)
    {
        var routerName = string.IsNullOrWhiteSpace(name) ? path : name;
        return string.IsNullOrEmpty(routerName) ? string.Empty : char.ToUpperInvariant(routerName[0]) + routerName[1..];
    }

    private static string GetRouterPath(SysMenu menu)
    {
        var routerPath = menu.Path;
        if (menu.ParentId != 0 && IsInnerLink(menu))
            return InnerLinkReplaceEach(routerPath);
        if (menu.ParentId == 0 && menu.MenuType == MarkKeConstants.TypeDir && menu.IsFrame == MarkKeConstants.NoFrame)
            return "/" + menu.Path;
        if (IsMenuFrame(menu))
            return "/";
        return routerPath;
    }

    private static string GetComponent(SysMenu menu)
    {
        var component = MarkKeConstants.Layout;
        if (!string.IsNullOrEmpty(menu.Component) && !IsMenuFrame(menu))
            component = menu.Component;
        else if (string.IsNullOrEmpty(menu.Component) && menu.ParentId != 0 && IsInnerLink(menu))
            component = MarkKeConstants.InnerLink;
        else if (string.IsNullOrEmpty(menu.Component) && IsParentView(menu))
            component = MarkKeConstants.ParentView;
        return component;
    }

    private static bool IsMenuFrame(SysMenu menu)
        => menu.ParentId == 0 && menu.MenuType == MarkKeConstants.TypeMenu && menu.IsFrame == MarkKeConstants.NoFrame;

    private static bool IsInnerLink(SysMenu menu)
        => menu.IsFrame == MarkKeConstants.NoFrame && IsHttp(menu.Path);

    private static bool IsParentView(SysMenu menu)
        => menu.ParentId != 0 && menu.MenuType == MarkKeConstants.TypeDir;

    private static bool IsHttp(string? path)
        => !string.IsNullOrEmpty(path) && (path.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || path.StartsWith("https://", StringComparison.OrdinalIgnoreCase));

    private static string InnerLinkReplaceEach(string path)
        => path.Replace("http://", "").Replace("https://", "").Replace("www.", "").Replace(".", "/").Replace(":", "/");
}
