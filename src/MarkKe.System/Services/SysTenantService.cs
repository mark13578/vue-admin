using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MarkKe.Common.Abstractions;
using MarkKe.Common.Constants;
using MarkKe.Common.Core.Page;
using MarkKe.Common.Exceptions;
using MarkKe.Common.Utils;
using MarkKe.Data;
using MarkKe.Data.Entities;
using MarkKe.Framework.Extensions;
using MarkKe.Framework.Services;

namespace MarkKe.System.Services;

/// <summary>建立租戶的輸入：租戶本身，加上第一位管理員的帳號與密碼。</summary>
public class TenantCreateRequest
{
    public string TenantCode { get; set; } = string.Empty;
    public string TenantName { get; set; } = string.Empty;
    public DateTime? ExpireTime { get; set; }
    public string? Remark { get; set; }
    public string AdminUserName { get; set; } = string.Empty;
    public string AdminPassword { get; set; } = string.Empty;
    /// <summary>使用專屬資料庫（需啟用 Tenant:DedicatedDatabase）。連線字串留空時依設定的範本（Tenant:DatabaseTemplate）產生。</summary>
    public bool DedicatedDatabase { get; set; }
    public string? DbConnection { get; set; }
}

/// <summary>
/// 租戶管理。只有平台（預設租戶）的使用者可以使用；其他租戶一律拒絕。
/// 建立租戶時會一併建立：公司部門、「租戶管理員」角色（只含租戶層級的選單）、第一位管理員帳號。
/// </summary>
public partial class SysTenantService : IDisposable
{
    [GeneratedRegex("^[a-z0-9][a-z0-9_-]{1,31}$")]
    private static partial Regex CodePattern();

    private readonly MarkKeDbContext _db;
    private readonly ITenantContext _tenant;
    private readonly IServiceScopeFactory _scopes;
    private readonly ICacheService _cache;
    private readonly CentralDb _central;
    private readonly TenantDatabaseService _dbs;
    private readonly TenantConnectionRouter _router;
    private MarkKeDbContext? _centralDb;

    public SysTenantService(MarkKeDbContext db, ITenantContext tenant, IServiceScopeFactory scopes, ICacheService cache,
        CentralDb central, TenantDatabaseService dbs, TenantConnectionRouter router)
    {
        _db = db;
        _tenant = tenant;
        _scopes = scopes;
        _cache = cache;
        _central = central;
        _dbs = dbs;
        _router = router;
    }

    /// <summary>租戶清單所在的主資料庫（平台管理員「進入」租戶時，一般的 _db 會連到那個租戶的資料庫，所以租戶本身一律用這個）。</summary>
    private MarkKeDbContext C => _centralDb ??= _central.Create();
    public void Dispose() => _centralDb?.Dispose();

    private void EnsurePlatform()
    {
        if (TenantMenuPolicy.IsRestricted(_tenant.HomeTenantId))
            throw new ServiceException("只有平台（預設租戶）的管理員可以管理租戶", 403);
    }

    // 到期時間以「伺服器所在時區」輸入與顯示，資料庫存 UTC。
    private static DateTime? ToUtc(DateTime? t)
        => t is null ? null : t.Value.Kind == DateTimeKind.Utc ? t : TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(t.Value, DateTimeKind.Unspecified), TimeZoneInfo.Local);

    private static DateTime? ToLocal(DateTime? utc)
        => utc is null ? null : TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc.Value, DateTimeKind.Utc), TimeZoneInfo.Local);

    // ------------------------------------------------------------------ 查詢
    public async Task<TableDataInfo> SelectTenantPageAsync(string? code, string? name, string? status, PageQuery page)
    {
        EnsurePlatform();
        var q = C.SysTenants.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(code)) q = q.Where(t => t.TenantCode.Contains(code.Trim().ToLower()));
        if (!string.IsNullOrWhiteSpace(name)) q = q.Where(t => t.TenantName.Contains(name));
        if (!string.IsNullOrWhiteSpace(status)) q = q.Where(t => t.Status == status);

        var total = await q.CountAsync();
        var tenants = await q.OrderBy(t => t.TenantId)
            .Skip((Math.Max(1, page.PageNum) - 1) * Math.Max(1, page.PageSize))
            .Take(Math.Max(1, page.PageSize))
            .ToListAsync();

        var ids = tenants.Select(t => t.TenantId).ToList();
        var counts = await _db.SysUsers.IgnoreQueryFilters().AsNoTracking()
            .Where(u => ids.Contains(u.TenantId) && u.DelFlag == MarkKeConstants.DelFlagExist)
            .GroupBy(u => u.TenantId).Select(g => new { TenantId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.TenantId, x => x.Count);
        // 有專屬資料庫的租戶，使用者在它自己的資料庫裡
        foreach (var d in tenants.Where(x => !string.IsNullOrEmpty(x.DbConnection)))
        {
            try
            {
                using var scope = _scopes.CreateScope();
                if (scope.ServiceProvider.GetRequiredService<ITenantContext>() is TenantContext tc) tc.Use(d.TenantId);
                counts[d.TenantId] = await scope.ServiceProvider.GetRequiredService<MarkKeDbContext>().SysUsers.CountAsync(u => u.DelFlag == MarkKeConstants.DelFlagExist);
            }
            catch (Exception) { counts.Remove(d.TenantId); }
        }

        var rows = tenants.Select(t => (object)new
        {
            t.TenantId, t.TenantCode, t.TenantName, t.Status,
            ExpireTime = ToLocal(t.ExpireTime),
            t.CreateTime, t.Remark,
            UserCount = counts.TryGetValue(t.TenantId, out var uc) ? (int?)uc : null,
            Dedicated = !string.IsNullOrEmpty(t.DbConnection),
            DbConnection = TenantDatabaseService.Mask(t.DbConnection),
            DbError = string.IsNullOrEmpty(t.DbConnection) ? null : (_dbs.Status.TryGetValue(t.TenantId, out var err) ? err : null),
            IsDefault = t.TenantId == TenantConstants.DefaultTenantId,
            Expired = t.ExpireTime is not null && t.ExpireTime <= DateTime.UtcNow
        }).ToList();
        return new TableDataInfo(rows, total);
    }

    public async Task<object?> SelectTenantByIdAsync(long tenantId)
    {
        EnsurePlatform();
        var t = await C.SysTenants.AsNoTracking().FirstOrDefaultAsync(x => x.TenantId == tenantId);
        return t is null ? null : new { t.TenantId, t.TenantCode, t.TenantName, t.Status, ExpireTime = ToLocal(t.ExpireTime), t.Remark, Dedicated = !string.IsNullOrEmpty(t.DbConnection), DbConnection = TenantDatabaseService.Mask(t.DbConnection) };
    }

    // ------------------------------------------------------------------ 建立
    public async Task<long> InsertTenantAsync(TenantCreateRequest req, string operatorName)
    {
        EnsurePlatform();

        var code = DbTenantProvider.NormalizeCode(req.TenantCode ?? string.Empty);
        var name = req.TenantName?.Trim() ?? string.Empty;
        var adminName = req.AdminUserName?.Trim() ?? string.Empty;

        if (!CodePattern().IsMatch(code)) throw new ServiceException("租戶代碼須為 2–32 個英文小寫、數字、底線或連字號，且以英數字開頭");
        if (name.Length is < 1 or > 100) throw new ServiceException("租戶名稱長度必須介於 1 和 100 個字元之間");
        if (adminName.Length is < 2 or > 20) throw new ServiceException("管理員帳號長度必須介於 2 和 20 個字元之間");
        // 新租戶一開始使用預設的登入原則
        if (LoginPolicy.Default.CheckPassword(req.AdminPassword) is { } pwdWhy) throw new ServiceException("管理員" + pwdWhy);
        var expire = ToUtc(req.ExpireTime);
        if (expire is not null && expire <= DateTime.UtcNow) throw new ServiceException("到期時間必須晚於現在");
        if (await C.SysTenants.AnyAsync(t => t.TenantCode == code))
            throw new ServiceException($"新增租戶「{name}」失敗，租戶代碼「{code}」已存在");

        string? conn = null;
        if (req.DedicatedDatabase)
        {
            if (!_dbs.DedicatedAllowed) throw new ServiceException("尚未啟用租戶專屬資料庫（設定 Tenant:DedicatedDatabase）");
            conn = string.IsNullOrWhiteSpace(req.DbConnection) ? _dbs.Derive(code) : req.DbConnection.Trim();
            if (conn is null) throw new ServiceException("請填寫資料庫連線字串（或在設定檔提供 Tenant:DatabaseTemplate 範本）");
            await CheckConnectionAsync(conn, null);
        }
        if (conn is not null) { await InsertDedicatedAsync(code, name, adminName, req, expire, conn, operatorName); return await C.SysTenants.Where(t => t.TenantCode == code).Select(t => t.TenantId).FirstAsync(); }

        // 新租戶的資料要以「新租戶」的身分寫入（寫入其他租戶的資料會被資料庫層拒絕），
        // 所以另開一個 scope 並把它的租戶設成新租戶，整個建立過程放在同一個交易裡。
        using var scope = _scopes.CreateScope();
        if (scope.ServiceProvider.GetRequiredService<ITenantContext>() is not TenantContext tenantContext)
            throw new InvalidOperationException("目前使用自訂的 ITenantContext，內建的「建立租戶」無法使用，請由授權系統建立租戶");
        var db = scope.ServiceProvider.GetRequiredService<MarkKeDbContext>();

        await using var tx = await db.Database.BeginTransactionAsync();
        var now = DateTime.UtcNow;

        var tenant = new SysTenant
        {
            TenantCode = code, TenantName = name, Status = MarkKeConstants.Normal, ExpireTime = expire,
            CreateBy = operatorName, CreateTime = now, Remark = req.Remark
        };
        db.SysTenants.Add(tenant);
        await db.SaveChangesAsync();
        tenantContext.Use(tenant.TenantId);

        await CreateTenantDataAsync(db, name, adminName, req.AdminPassword, operatorName, now);
        await tx.CommitAsync();
        return tenant.TenantId;
    }

    /// <summary>租戶專屬資料庫：租戶本身記在主資料庫，租戶的資料（部門、角色、管理員）建在它自己的資料庫。</summary>
    private async Task InsertDedicatedAsync(string code, string name, string adminName, TenantCreateRequest req, DateTime? expire, string conn, string operatorName)
    {
        var now = DateTime.UtcNow;
        var tenant = new SysTenant { TenantCode = code, TenantName = name, Status = MarkKeConstants.Normal, ExpireTime = expire, CreateBy = operatorName, CreateTime = now, Remark = req.Remark, DbConnection = conn };
        C.SysTenants.Add(tenant);
        await C.SaveChangesAsync();
        try
        {
            await _dbs.ProvisionAsync(tenant.TenantId, conn);
            using var scope = _scopes.CreateScope();
            if (scope.ServiceProvider.GetRequiredService<ITenantContext>() is not TenantContext tc)
                throw new InvalidOperationException("目前使用自訂的 ITenantContext，內建的「建立租戶」無法使用，請由授權系統建立租戶");
            tc.Use(tenant.TenantId);
            var db = scope.ServiceProvider.GetRequiredService<MarkKeDbContext>();
            await using var tx = await db.Database.BeginTransactionAsync();
            await CreateTenantDataAsync(db, name, adminName, req.AdminPassword, operatorName, now);
            await tx.CommitAsync();
        }
        catch
        {
            _router.Remove(tenant.TenantId);
            C.SysTenants.Remove(tenant);
            await C.SaveChangesAsync();
            throw;
        }
    }

    /// <summary>專屬資料庫的連線字串不可與主資料庫、或其他租戶重複。</summary>
    private async Task CheckConnectionAsync(string conn, long? exceptTenantId)
    {
        if (conn.Length > 1000) throw new ServiceException("連線字串太長");
        if (string.Equals(conn.Trim(), _router.Main.Trim(), StringComparison.OrdinalIgnoreCase)) throw new ServiceException("專屬資料庫不可與主資料庫相同");
        if (await C.SysTenants.AnyAsync(t => t.DbConnection == conn && t.TenantId != (exceptTenantId ?? 0))) throw new ServiceException("這個資料庫已經被其他租戶使用");
    }

    /// <summary>建立租戶的第一批資料：公司部門、「租戶管理員」角色（含所有租戶層級的選單）、第一位管理員帳號。呼叫端負責交易。</summary>
    private static async Task CreateTenantDataAsync(MarkKeDbContext db, string name, string adminName, string adminPassword, string operatorName, DateTime now)
    {
        var dept = new SysDept
        {
            ParentId = 0, Ancestors = "0", DeptName = name, OrderNum = 0, Status = MarkKeConstants.Normal,
            DelFlag = MarkKeConstants.DelFlagExist, CreateBy = operatorName, CreateTime = now
        };
        var role = new SysRole
        {
            RoleName = "租戶管理員", RoleKey = "tenantadmin", RoleSort = 1, DataScope = "1",
            MenuCheckStrictly = true, DeptCheckStrictly = true, Status = MarkKeConstants.Normal,
            DelFlag = MarkKeConstants.DelFlagExist, CreateBy = operatorName, CreateTime = now, Remark = "建立租戶時自動建立"
        };
        db.SysDepts.Add(dept);
        db.SysRoles.Add(role);
        await db.SaveChangesAsync();

        // 租戶管理員拿到所有「租戶層級」的選單（平台層級的選單即使加了也不會生效，這裡就不加）
        var menus = await db.SysMenus.AsNoTracking().Select(m => new { m.MenuId, m.Perms }).ToListAsync();
        foreach (var m in menus.Where(m => !TenantMenuPolicy.IsPlatformOnly(m.MenuId, m.Perms)))
            db.SysRoleMenus.Add(new SysRoleMenu { RoleId = role.RoleId, MenuId = m.MenuId });

        var user = new SysUser
        {
            UserName = adminName, NickName = "管理員", UserType = "00", DeptId = dept.DeptId,
            Password = SecurityUtils.HashPassword(adminPassword), Status = MarkKeConstants.Normal,
            DelFlag = MarkKeConstants.DelFlagExist, AuthSource = "local", PwdUpdateDate = now,
            CreateBy = operatorName, CreateTime = now, Remark = "租戶管理員"
        };
        db.SysUsers.Add(user);
        await db.SaveChangesAsync();
        db.SysUserRoles.Add(new SysUserRole { UserId = user.UserId, RoleId = role.RoleId });
        await db.SaveChangesAsync();
    }

    // ------------------------------------------------------------------ 修改
    /// <summary>修改名稱、到期時間、備註（租戶代碼建立後不可改，狀態用 <see cref="ChangeStatusAsync"/>）。</summary>
    public async Task UpdateTenantAsync(long tenantId, string? tenantName, DateTime? expireTime, string? remark, string operatorName)
    {
        EnsurePlatform();
        var t = await C.SysTenants.FirstOrDefaultAsync(x => x.TenantId == tenantId)
            ?? throw new ServiceException("租戶不存在");
        var name = tenantName?.Trim() ?? string.Empty;
        if (name.Length is < 1 or > 100) throw new ServiceException("租戶名稱長度必須介於 1 和 100 個字元之間");

        var expire = ToUtc(expireTime);
        if (t.TenantId == TenantConstants.DefaultTenantId && expire is not null)
            throw new ServiceException("預設租戶不可設定到期時間");
        if (expire is not null && expire != t.ExpireTime && expire <= DateTime.UtcNow)
            throw new ServiceException("到期時間必須晚於現在");

        t.TenantName = name;
        t.ExpireTime = expire;
        t.Remark = remark;
        t.UpdateBy = operatorName;
        t.UpdateTime = DateTime.UtcNow;
        await C.SaveChangesAsync();
        await _cache.RemoveAsync(DbTenantProvider.CacheKey(tenantId));
    }

    public async Task ChangeStatusAsync(long tenantId, string status, string operatorName)
    {
        EnsurePlatform();
        if (status != MarkKeConstants.Normal && status != MarkKeConstants.Disable) throw new ServiceException("不合法的狀態");
        if (tenantId == TenantConstants.DefaultTenantId && status == MarkKeConstants.Disable)
            throw new ServiceException("預設租戶（平台本身）不可停用");
        var t = await C.SysTenants.FirstOrDefaultAsync(x => x.TenantId == tenantId)
            ?? throw new ServiceException("租戶不存在");
        t.Status = status;
        t.UpdateBy = operatorName;
        t.UpdateTime = DateTime.UtcNow;
        await C.SaveChangesAsync();
        await _cache.RemoveAsync(DbTenantProvider.CacheKey(tenantId));   // 立即生效，不必等快取過期
    }

    /// <summary>重設租戶內某位使用者的密碼（平台管理員無法登入租戶，租戶管理員忘記密碼時用）。</summary>
    public async Task ResetUserPasswordAsync(long tenantId, string userName, string password)
    {
        EnsurePlatform();
        if (!await C.SysTenants.AnyAsync(t => t.TenantId == tenantId)) throw new ServiceException("租戶不存在");

        // 以該租戶的身分寫入
        using var scope = _scopes.CreateScope();
        if (scope.ServiceProvider.GetRequiredService<ITenantContext>() is not TenantContext tc)
            throw new InvalidOperationException("目前使用自訂的 ITenantContext，無法重設密碼");
        tc.Use(tenantId);
        var db = scope.ServiceProvider.GetRequiredService<MarkKeDbContext>();
        var target = await db.SysUsers.FirstOrDefaultAsync(u => u.UserName == userName && u.DelFlag == MarkKeConstants.DelFlagExist)
            ?? throw new ServiceException("該租戶沒有這個使用者");
        if (!string.Equals(target.AuthSource, "local", StringComparison.OrdinalIgnoreCase))
            throw new ServiceException("此帳號使用外部認證，不能在這裡重設密碼");
        var policy = await scope.ServiceProvider.GetRequiredService<LoginPolicyService>().GetAsync();   // 用該租戶自己的密碼規則
        LoginPolicyService.EnsurePasswordValid(policy, password);
        target.Password = SecurityUtils.HashPassword(password);
        target.PwdUpdateDate = policy.ForceChangeInitialPassword ? null : DateTime.UtcNow;
        await db.SaveChangesAsync();
    }

    // ------------------------------------------------------------------ 刪除
    /// <summary>
    /// 永久刪除租戶與它的所有資料（使用者、角色、部門、職位、公告、日誌）。
    /// 為了避免誤刪，只允許刪除「已停用」的租戶；預設租戶不可刪除。無法復原。
    /// </summary>
    public async Task DeleteTenantAsync(long tenantId)
    {
        EnsurePlatform();
        if (tenantId == TenantConstants.DefaultTenantId) throw new ServiceException("預設租戶（平台本身）不可刪除");
        var t = await C.SysTenants.AsNoTracking().FirstOrDefaultAsync(x => x.TenantId == tenantId)
            ?? throw new ServiceException("租戶不存在");
        if (t.Status != MarkKeConstants.Disable) throw new ServiceException("請先停用租戶，才能刪除");

        var jobs = await _db.SysJobs.CountAsync(j => j.TenantId == tenantId);
        if (jobs > 0) throw new ServiceException($"還有 {jobs} 個排程工作指定在這個租戶下執行，請先刪除或改派這些工作");

        using var scope = _scopes.CreateScope();
        if (scope.ServiceProvider.GetRequiredService<ITenantContext>() is not TenantContext tc)
            throw new InvalidOperationException("目前使用自訂的 ITenantContext，無法刪除租戶");
        tc.Use(tenantId);
        var db = scope.ServiceProvider.GetRequiredService<MarkKeDbContext>();   // 之後的查詢與批次刪除都只作用在這個租戶

        await using var tx = await db.Database.BeginTransactionAsync();
        var userIds = await db.SysUsers.Select(u => u.UserId).ToListAsync();
        var roleIds = await db.SysRoles.Select(r => r.RoleId).ToListAsync();

        await db.SysUserRoles.Where(x => userIds.Contains(x.UserId)).ExecuteDeleteAsync();
        await db.SysUserPosts.Where(x => userIds.Contains(x.UserId)).ExecuteDeleteAsync();
        await db.SysNoticeReads.Where(x => userIds.Contains(x.UserId)).ExecuteDeleteAsync();
        await db.SysRoleMenus.Where(x => roleIds.Contains(x.RoleId)).ExecuteDeleteAsync();
        await db.SysRoleDepts.Where(x => roleIds.Contains(x.RoleId)).ExecuteDeleteAsync();
        await db.SysUsers.ExecuteDeleteAsync();
        await db.SysRoles.ExecuteDeleteAsync();
        await db.SysDepts.ExecuteDeleteAsync();
        await db.SysPosts.ExecuteDeleteAsync();
        await db.SysNotices.ExecuteDeleteAsync();
        await db.SysOperLogs.ExecuteDeleteAsync();
        await db.SysLogininfors.ExecuteDeleteAsync();
        await db.SysLoginPolicies.ExecuteDeleteAsync();
        await tx.CommitAsync();
        await C.SysTenants.Where(x => x.TenantId == tenantId).ExecuteDeleteAsync();

        // 模組與擴充自己的資料（通知、客製資料表…）
        foreach (var cleaner in scope.ServiceProvider.GetServices<ITenantDataCleaner>())
            await cleaner.DeleteTenantDataAsync(tenantId);
        _router.Remove(tenantId);   // 專屬資料庫本身不會被刪除（資料庫的去留由管理者決定），只是不再連線

        await _cache.RemoveAsync(DbTenantProvider.CacheKey(tenantId));
    }
}
