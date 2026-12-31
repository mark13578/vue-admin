using Microsoft.EntityFrameworkCore;
using MarkKe.Common.Abstractions;
using MarkKe.Common.Utils;
using MarkKe.Data.Entities;

namespace MarkKe.Data;

/// <summary>
/// 多資料庫自動建表與台灣繁體中文初始資料 Seed 器
/// 支援 MySQL / SQL Server / PostgreSQL / SQLite
/// </summary>
public static class DatabaseSeeder
{
    public static async Task InitializeAsync(MarkKeDbContext db, bool autoMigrate = true, bool autoSeed = true, CancellationToken ct = default)
    {
        if (autoMigrate)
        {
            await db.Database.EnsureCreatedAsync(ct);
            await TenantSchema.EnsureAsync(db, ct);   // 既有資料庫補上多租戶欄位與預設租戶
            await ExtensionTables.SyncSchemaAsync(db, ct);   // 新版新增的資料表與欄位（只新增，不改既有的）
        }

        if (!autoSeed) return;

        if (await db.SysUsers.AnyAsync(ct))
        {
            // 既有資料庫不會重跑 Seed，但新版新增的選單要補進去
            await UpgradeExistingAsync(db, ct);
            return;
        }

        var now = DateTime.UtcNow;
        var defaultPwdHash = SecurityUtils.HashPassword("admin123");

        await InsertWithIdentityAsync(db, "sys_dept", async () =>
        {
            db.SysDepts.AddRange(
                new SysDept { DeptId = 100, ParentId = 0, Ancestors = "0", DeptName = "小柯科技", OrderNum = 0, Leader = "小柯", LeaderUserId = 1, Phone = "0912345678", Email = "ry@example.com", Status = "0", DelFlag = "0", CreateBy = "admin", CreateTime = now },
                new SysDept { DeptId = 101, ParentId = 100, Ancestors = "0,100", DeptName = "台北總公司", OrderNum = 1, Leader = "小柯", LeaderUserId = 1, Phone = "0912345678", Email = "ry@example.com", Status = "0", DelFlag = "0", CreateBy = "admin", CreateTime = now },
                new SysDept { DeptId = 102, ParentId = 100, Ancestors = "0,100", DeptName = "高雄分公司", OrderNum = 2, Leader = "小柯", LeaderUserId = 1, Phone = "0912345678", Email = "ry@example.com", Status = "0", DelFlag = "0", CreateBy = "admin", CreateTime = now },
                new SysDept { DeptId = 103, ParentId = 101, Ancestors = "0,100,101", DeptName = "研發部", OrderNum = 1, Leader = "小柯", LeaderUserId = 1, Phone = "0912345678", Email = "ry@example.com", Status = "0", DelFlag = "0", CreateBy = "admin", CreateTime = now },
                new SysDept { DeptId = 104, ParentId = 101, Ancestors = "0,100,101", DeptName = "行銷部", OrderNum = 2, Leader = "小柯", LeaderUserId = 1, Phone = "0912345678", Email = "ry@example.com", Status = "0", DelFlag = "0", CreateBy = "admin", CreateTime = now },
                new SysDept { DeptId = 105, ParentId = 101, Ancestors = "0,100,101", DeptName = "品保部", OrderNum = 3, Leader = "小柯", LeaderUserId = 1, Phone = "0912345678", Email = "ry@example.com", Status = "0", DelFlag = "0", CreateBy = "admin", CreateTime = now },
                new SysDept { DeptId = 106, ParentId = 101, Ancestors = "0,100,101", DeptName = "財務部", OrderNum = 4, Leader = "小柯", LeaderUserId = 1, Phone = "0912345678", Email = "ry@example.com", Status = "0", DelFlag = "0", CreateBy = "admin", CreateTime = now },
                new SysDept { DeptId = 107, ParentId = 101, Ancestors = "0,100,101", DeptName = "維運部", OrderNum = 5, Leader = "小柯", LeaderUserId = 1, Phone = "0912345678", Email = "ry@example.com", Status = "0", DelFlag = "0", CreateBy = "admin", CreateTime = now },
                new SysDept { DeptId = 108, ParentId = 102, Ancestors = "0,100,102", DeptName = "行銷部", OrderNum = 1, Leader = "小柯", LeaderUserId = 1, Phone = "0912345678", Email = "ry@example.com", Status = "0", DelFlag = "0", CreateBy = "admin", CreateTime = now },
                new SysDept { DeptId = 109, ParentId = 102, Ancestors = "0,100,102", DeptName = "財務部", OrderNum = 2, Leader = "小柯", LeaderUserId = 1, Phone = "0912345678", Email = "ry@example.com", Status = "0", DelFlag = "0", CreateBy = "admin", CreateTime = now }
            );
            await db.SaveChangesAsync(ct);
        }, ct);

        await InsertWithIdentityAsync(db, "sys_user", async () =>
        {
            db.SysUsers.AddRange(
                new SysUser { UserId = 1, DeptId = 103, UserName = "admin", NickName = "系統管理員", UserType = "00", Email = "admin@example.com", Phonenumber = "0912345678", Sex = "1", Avatar = "", Password = defaultPwdHash, Status = "0", DelFlag = "0", LoginIp = "127.0.0.1", LoginDate = now, PwdUpdateDate = now, AuthSource = "local", CreateBy = "admin", CreateTime = now, Remark = "系統管理員" },
                new SysUser { UserId = 2, DeptId = 105, UserName = "ry", NickName = "測試人員", UserType = "00", Email = "ry@example.com", Phonenumber = "0922345678", Sex = "1", Avatar = "", Password = defaultPwdHash, Status = "0", DelFlag = "0", LoginIp = "127.0.0.1", LoginDate = now, PwdUpdateDate = now, AuthSource = "local", CreateBy = "admin", CreateTime = now, Remark = "測試人員" }
            );
            await db.SaveChangesAsync(ct);
        }, ct);

        await InsertWithIdentityAsync(db, "sys_post", async () =>
        {
            db.SysPosts.AddRange(
                new SysPost { PostId = 1, PostCode = "ceo", PostName = "董事長", PostSort = 1, Status = "0", CreateBy = "admin", CreateTime = now },
                new SysPost { PostId = 2, PostCode = "se", PostName = "專案經理", PostSort = 2, Status = "0", CreateBy = "admin", CreateTime = now },
                new SysPost { PostId = 3, PostCode = "hr", PostName = "人力資源", PostSort = 3, Status = "0", CreateBy = "admin", CreateTime = now },
                new SysPost { PostId = 4, PostCode = "user", PostName = "一般員工", PostSort = 4, Status = "0", CreateBy = "admin", CreateTime = now }
            );
            await db.SaveChangesAsync(ct);
        }, ct);

        await InsertWithIdentityAsync(db, "sys_role", async () =>
        {
            db.SysRoles.AddRange(
                new SysRole { RoleId = 1, RoleName = "超級管理員", RoleKey = "admin", RoleSort = 1, DataScope = "1", MenuCheckStrictly = true, DeptCheckStrictly = true, Status = "0", DelFlag = "0", CreateBy = "admin", CreateTime = now, Remark = "超級管理員" },
                new SysRole { RoleId = 2, RoleName = "一般角色", RoleKey = "common", RoleSort = 2, DataScope = "2", MenuCheckStrictly = true, DeptCheckStrictly = true, Status = "0", DelFlag = "0", CreateBy = "admin", CreateTime = now, Remark = "一般角色" }
            );
            await db.SaveChangesAsync(ct);
        }, ct);

        var menus = await SeedMenusAsync(db, now, ct);

        db.SysUserRoles.AddRange(
            new SysUserRole { UserId = 1, RoleId = 1 },
            new SysUserRole { UserId = 2, RoleId = 2 }
        );

        foreach (var m in menus)
        {
            db.SysRoleMenus.Add(new SysRoleMenu { RoleId = 2, MenuId = m.MenuId });
        }

        db.SysRoleDepts.AddRange(
            new SysRoleDept { RoleId = 2, DeptId = 100 },
            new SysRoleDept { RoleId = 2, DeptId = 101 },
            new SysRoleDept { RoleId = 2, DeptId = 105 }
        );

        db.SysUserPosts.AddRange(
            new SysUserPost { UserId = 1, PostId = 1 },
            new SysUserPost { UserId = 2, PostId = 2 }
        );
        await db.SaveChangesAsync(ct);

        await SeedDictsAndConfigAsync(db, now, ct);

        await InsertWithIdentityAsync(db, "sys_notice", async () =>
        {
            db.SysNotices.AddRange(
                new SysNotice { NoticeId = 1, NoticeTitle = "系統通知：小柯後台框架（.NET 10 繁體中文版）已上線", NoticeType = "2", NoticeContent = "<p>歡迎使用小柯後台框架（.NET 10 繁體中文版）。</p>", Status = "0", CreateBy = "admin", CreateTime = now, Remark = "系統管理員" },
                new SysNotice { NoticeId = 2, NoticeTitle = "維護通知：系統例行維護說明", NoticeType = "1", NoticeContent = "<p>例行系統備份與維護作業通知。</p>", Status = "0", CreateBy = "admin", CreateTime = now, Remark = "系統管理員" }
            );
            await db.SaveChangesAsync(ct);
        }, ct);

        await InsertWithIdentityAsync(db, "sys_job", async () =>
        {
            db.SysJobs.AddRange(
                new SysJob { JobId = 1, JobName = "系統預設（無參數）", JobGroup = "DEFAULT", InvokeTarget = "ryTask.ryNoParams", TenantId = 1, CronExpression = "0/10 * * * * ?", MisfirePolicy = "3", Concurrent = "1", Status = "1", CreateBy = "admin", CreateTime = now },
                new SysJob { JobId = 2, JobName = "系統預設（有參數）", JobGroup = "DEFAULT", InvokeTarget = "ryTask.ryParams('ry')", TenantId = 1, CronExpression = "0/15 * * * * ?", MisfirePolicy = "3", Concurrent = "1", Status = "1", CreateBy = "admin", CreateTime = now },
                new SysJob { TenantId = 1, JobId = 3, JobName = "系統預設（多參數）", JobGroup = "DEFAULT", InvokeTarget = "ryTask.ryMultipleParams('ry', true, 2000L, 316.50D, 100)", CronExpression = "0/20 * * * * ?", MisfirePolicy = "3", Concurrent = "1", Status = "1", CreateBy = "admin", CreateTime = now }
            );
            await db.SaveChangesAsync(ct);
        }, ct);
    }


    /// <summary>
    /// 租戶專屬資料庫的建立與升級：建表／補欄位，並放入全域資料（選單、字典、參數）。
    /// 不放示範的部門、使用者、角色（租戶自己的資料由「建立租戶」流程產生）。可重複執行。
    /// </summary>
    public static async Task InitializeTenantDatabaseAsync(MarkKeDbContext db, CancellationToken ct = default)
    {
        await db.Database.EnsureCreatedAsync(ct);
        await ExtensionTables.SyncSchemaAsync(db, ct);
        if (await db.SysMenus.AnyAsync(ct)) { await UpgradeExistingAsync(db, ct); return; }
        var now = DateTime.UtcNow;
        await SeedMenusAsync(db, now, ct);
        await SeedDictsAndConfigAsync(db, now, ct);
    }

    private static async Task<List<SysMenu>> SeedMenusAsync(MarkKeDbContext db, DateTime now, CancellationToken ct)
    {
        var menus = BuildSeedMenus(now);
        await InsertWithIdentityAsync(db, "sys_menu", async () =>
        {
            db.SysMenus.AddRange(menus);
            await db.SaveChangesAsync(ct);
        }, ct);

        return menus;
    }

    private static async Task SeedDictsAndConfigAsync(MarkKeDbContext db, DateTime now, CancellationToken ct)
    {
        await InsertWithIdentityAsync(db, "sys_dict_type", async () =>
        {
            db.SysDictTypes.AddRange(
                new SysDictType { DictId = 1, DictName = "使用者性別", DictType = "sys_user_sex", Status = "0", CreateBy = "admin", CreateTime = now, Remark = "使用者性別列表" },
                new SysDictType { DictId = 2, DictName = "選單狀態", DictType = "sys_show_hide", Status = "0", CreateBy = "admin", CreateTime = now, Remark = "選單狀態列表" },
                new SysDictType { DictId = 3, DictName = "系統開關", DictType = "sys_normal_disable", Status = "0", CreateBy = "admin", CreateTime = now, Remark = "系統開關列表" },
                new SysDictType { DictId = 4, DictName = "任務狀態", DictType = "sys_job_status", Status = "0", CreateBy = "admin", CreateTime = now, Remark = "任務狀態列表" },
                new SysDictType { DictId = 5, DictName = "任務分組", DictType = "sys_job_group", Status = "0", CreateBy = "admin", CreateTime = now, Remark = "任務分組列表" },
                new SysDictType { DictId = 6, DictName = "系統是否", DictType = "sys_yes_no", Status = "0", CreateBy = "admin", CreateTime = now, Remark = "系統是否列表" },
                new SysDictType { DictId = 7, DictName = "通知類型", DictType = "sys_notice_type", Status = "0", CreateBy = "admin", CreateTime = now, Remark = "通知類型列表" },
                new SysDictType { DictId = 8, DictName = "通知狀態", DictType = "sys_notice_status", Status = "0", CreateBy = "admin", CreateTime = now, Remark = "通知狀態列表" },
                new SysDictType { DictId = 9, DictName = "操作類型", DictType = "sys_oper_type", Status = "0", CreateBy = "admin", CreateTime = now, Remark = "操作類型列表" },
                new SysDictType { DictId = 10, DictName = "系統狀態", DictType = "sys_common_status", Status = "0", CreateBy = "admin", CreateTime = now, Remark = "登入狀態列表" }
            );
            await db.SaveChangesAsync(ct);
        }, ct);

        await InsertWithIdentityAsync(db, "sys_dict_data", async () =>
        {
            db.SysDictData.AddRange(
                new SysDictData { DictCode = 1, DictSort = 1, DictLabel = "男", DictValue = "0", DictType = "sys_user_sex", ListClass = "", IsDefault = "Y", Status = "0", CreateBy = "admin", CreateTime = now, Remark = "性別男" },
                new SysDictData { DictCode = 2, DictSort = 2, DictLabel = "女", DictValue = "1", DictType = "sys_user_sex", ListClass = "", IsDefault = "N", Status = "0", CreateBy = "admin", CreateTime = now, Remark = "性別女" },
                new SysDictData { DictCode = 3, DictSort = 3, DictLabel = "未知", DictValue = "2", DictType = "sys_user_sex", ListClass = "", IsDefault = "N", Status = "0", CreateBy = "admin", CreateTime = now, Remark = "性別未知" },
                new SysDictData { DictCode = 4, DictSort = 1, DictLabel = "顯示", DictValue = "0", DictType = "sys_show_hide", ListClass = "primary", IsDefault = "Y", Status = "0", CreateBy = "admin", CreateTime = now, Remark = "顯示選單" },
                new SysDictData { DictCode = 5, DictSort = 2, DictLabel = "隱藏", DictValue = "1", DictType = "sys_show_hide", ListClass = "danger", IsDefault = "N", Status = "0", CreateBy = "admin", CreateTime = now, Remark = "隱藏選單" },
                new SysDictData { DictCode = 6, DictSort = 1, DictLabel = "正常", DictValue = "0", DictType = "sys_normal_disable", ListClass = "primary", IsDefault = "Y", Status = "0", CreateBy = "admin", CreateTime = now, Remark = "正常狀態" },
                new SysDictData { DictCode = 7, DictSort = 2, DictLabel = "停用", DictValue = "1", DictType = "sys_normal_disable", ListClass = "danger", IsDefault = "N", Status = "0", CreateBy = "admin", CreateTime = now, Remark = "停用狀態" },
                new SysDictData { DictCode = 8, DictSort = 1, DictLabel = "正常", DictValue = "0", DictType = "sys_job_status", ListClass = "primary", IsDefault = "Y", Status = "0", CreateBy = "admin", CreateTime = now, Remark = "正常狀態" },
                new SysDictData { DictCode = 9, DictSort = 2, DictLabel = "暫停", DictValue = "1", DictType = "sys_job_status", ListClass = "danger", IsDefault = "N", Status = "0", CreateBy = "admin", CreateTime = now, Remark = "暫停狀態" },
                new SysDictData { DictCode = 10, DictSort = 1, DictLabel = "預設", DictValue = "DEFAULT", DictType = "sys_job_group", ListClass = "", IsDefault = "Y", Status = "0", CreateBy = "admin", CreateTime = now, Remark = "預設分組" },
                new SysDictData { DictCode = 11, DictSort = 2, DictLabel = "系統", DictValue = "SYSTEM", DictType = "sys_job_group", ListClass = "", IsDefault = "N", Status = "0", CreateBy = "admin", CreateTime = now, Remark = "系統分組" },
                new SysDictData { DictCode = 12, DictSort = 1, DictLabel = "是", DictValue = "Y", DictType = "sys_yes_no", ListClass = "primary", IsDefault = "Y", Status = "0", CreateBy = "admin", CreateTime = now, Remark = "系統預設是" },
                new SysDictData { DictCode = 13, DictSort = 2, DictLabel = "否", DictValue = "N", DictType = "sys_yes_no", ListClass = "danger", IsDefault = "N", Status = "0", CreateBy = "admin", CreateTime = now, Remark = "系統預設否" },
                new SysDictData { DictCode = 14, DictSort = 1, DictLabel = "通知", DictValue = "1", DictType = "sys_notice_type", ListClass = "warning", IsDefault = "Y", Status = "0", CreateBy = "admin", CreateTime = now, Remark = "通知" },
                new SysDictData { DictCode = 15, DictSort = 2, DictLabel = "公告", DictValue = "2", DictType = "sys_notice_type", ListClass = "success", IsDefault = "N", Status = "0", CreateBy = "admin", CreateTime = now, Remark = "公告" },
                new SysDictData { DictCode = 16, DictSort = 1, DictLabel = "正常", DictValue = "0", DictType = "sys_notice_status", ListClass = "primary", IsDefault = "Y", Status = "0", CreateBy = "admin", CreateTime = now, Remark = "正常狀態" },
                new SysDictData { DictCode = 17, DictSort = 2, DictLabel = "關閉", DictValue = "1", DictType = "sys_notice_status", ListClass = "danger", IsDefault = "N", Status = "0", CreateBy = "admin", CreateTime = now, Remark = "關閉狀態" },
                new SysDictData { DictCode = 18, DictSort = 99, DictLabel = "其他", DictValue = "0", DictType = "sys_oper_type", ListClass = "info", IsDefault = "N", Status = "0", CreateBy = "admin", CreateTime = now, Remark = "其他操作" },
                new SysDictData { DictCode = 19, DictSort = 1, DictLabel = "新增", DictValue = "1", DictType = "sys_oper_type", ListClass = "info", IsDefault = "N", Status = "0", CreateBy = "admin", CreateTime = now, Remark = "新增操作" },
                new SysDictData { DictCode = 20, DictSort = 2, DictLabel = "修改", DictValue = "2", DictType = "sys_oper_type", ListClass = "info", IsDefault = "N", Status = "0", CreateBy = "admin", CreateTime = now, Remark = "修改操作" },
                new SysDictData { DictCode = 21, DictSort = 3, DictLabel = "刪除", DictValue = "3", DictType = "sys_oper_type", ListClass = "danger", IsDefault = "N", Status = "0", CreateBy = "admin", CreateTime = now, Remark = "刪除操作" },
                new SysDictData { DictCode = 22, DictSort = 4, DictLabel = "授權", DictValue = "4", DictType = "sys_oper_type", ListClass = "primary", IsDefault = "N", Status = "0", CreateBy = "admin", CreateTime = now, Remark = "授權操作" },
                new SysDictData { DictCode = 23, DictSort = 5, DictLabel = "匯出", DictValue = "5", DictType = "sys_oper_type", ListClass = "warning", IsDefault = "N", Status = "0", CreateBy = "admin", CreateTime = now, Remark = "匯出操作" },
                new SysDictData { DictCode = 24, DictSort = 6, DictLabel = "匯入", DictValue = "6", DictType = "sys_oper_type", ListClass = "warning", IsDefault = "N", Status = "0", CreateBy = "admin", CreateTime = now, Remark = "匯入操作" },
                new SysDictData { DictCode = 25, DictSort = 7, DictLabel = "強制登出", DictValue = "7", DictType = "sys_oper_type", ListClass = "danger", IsDefault = "N", Status = "0", CreateBy = "admin", CreateTime = now, Remark = "強制登出操作" },
                new SysDictData { DictCode = 26, DictSort = 8, DictLabel = "產生程式碼", DictValue = "8", DictType = "sys_oper_type", ListClass = "warning", IsDefault = "N", Status = "0", CreateBy = "admin", CreateTime = now, Remark = "產生程式碼操作" },
                new SysDictData { DictCode = 27, DictSort = 9, DictLabel = "清空資料", DictValue = "9", DictType = "sys_oper_type", ListClass = "danger", IsDefault = "N", Status = "0", CreateBy = "admin", CreateTime = now, Remark = "清空資料操作" },
                new SysDictData { DictCode = 28, DictSort = 1, DictLabel = "成功", DictValue = "0", DictType = "sys_common_status", ListClass = "primary", IsDefault = "N", Status = "0", CreateBy = "admin", CreateTime = now, Remark = "正常狀態" },
                new SysDictData { DictCode = 29, DictSort = 2, DictLabel = "失敗", DictValue = "1", DictType = "sys_common_status", ListClass = "danger", IsDefault = "N", Status = "0", CreateBy = "admin", CreateTime = now, Remark = "失敗狀態" }
            );
            await db.SaveChangesAsync(ct);
        }, ct);

        await InsertWithIdentityAsync(db, "sys_config", async () =>
        {
            db.SysConfigs.AddRange(
                new SysConfig { ConfigId = 1, ConfigName = "主框架頁-預設佈景樣式名稱", ConfigKey = "sys.index.skinName", ConfigValue = "skin-blue", ConfigType = "Y", CreateBy = "admin", CreateTime = now, Remark = "藍色 skin-blue、綠色 skin-green、紫色 skin-purple、紅色 skin-red、黃色 skin-yellow" },
                new SysConfig { ConfigId = 3, ConfigName = "主框架頁-側邊欄主題", ConfigKey = "sys.index.sideTheme", ConfigValue = "theme-dark", ConfigType = "Y", CreateBy = "admin", CreateTime = now, Remark = "深色主題 theme-dark，淺色主題 theme-light" },
                new SysConfig { ConfigId = 6, ConfigName = "使用者登入-黑名單列表", ConfigKey = "sys.login.blackIPList", ConfigValue = "", ConfigType = "Y", CreateBy = "admin", CreateTime = now, Remark = "設定登入 IP 黑名單限制，多個項目以 ; 分隔" }
            );
            await db.SaveChangesAsync(ct);
        }, ct);

    }

    private const long HealthMenuId = 118;
    private const long TenantMenuId = 119;
    private const long LoginPolicyMenuId = 120;

    /// <summary>
    /// 對「已有資料」的資料庫補上新版新增的選單：系統監控 → 健康狀態、系統管理 → 租戶管理。
    /// 以選單是否存在判斷；不想看到的選單請在選單管理「停用」，不要刪除（刪除後下次啟動會再補回來）。
    /// 補上時，原本就能看到「伺服器監控」（平台層級）的角色一併取得新選單。
    /// </summary>
    private static async Task UpgradeExistingAsync(MarkKeDbContext db, CancellationToken ct)
    {
        await AddMenusIfMissingAsync(db, HealthMenuId, "monitor:health:list", parentId: 2, now => [HealthMenu(now)], ct);
        await AddMenusIfMissingAsync(db, TenantMenuId, "system:tenant:list", parentId: 1, TenantMenus, ct);

        // 登入原則是租戶層級的設定：除了平台角色，每個租戶的「租戶管理員」角色也要拿到
        if (await AddMenusIfMissingAsync(db, LoginPolicyMenuId, "system:loginPolicy:query", parentId: 1, LoginPolicyMenus, ct))
        {
            var tenantAdminRoleIds = await db.SysRoles.IgnoreQueryFilters().Where(r => r.RoleKey == "tenantadmin").Select(r => r.RoleId).ToListAsync(ct);
            foreach (var roleId in tenantAdminRoleIds)
                foreach (var menuId in new[] { LoginPolicyMenuId, 1110, 1111 })
                    if (!await db.SysRoleMenus.AnyAsync(rm => rm.RoleId == roleId && rm.MenuId == menuId, ct))
                        db.SysRoleMenus.Add(new SysRoleMenu { RoleId = roleId, MenuId = menuId });
            await db.SaveChangesAsync(ct);
        }

        await MigrateLegacyLoginConfigAsync(db, ct);
    }

    /// <summary>
    /// 舊版把驗證碼、註冊、初始密碼、密碼規則放在「參數設定」（全域、而且多半沒有真正生效）。
    /// 改為租戶的登入原則後，把預設租戶現有的值搬過去並移除這幾筆參數，避免兩處設定互相矛盾。
    /// </summary>
    private static async Task MigrateLegacyLoginConfigAsync(MarkKeDbContext db, CancellationToken ct)
    {
        string[] keys = ["sys.account.captchaEnabled", "sys.account.registerUser", "sys.user.initPassword",
                         "sys.account.initPasswordModify", "sys.account.passwordValidateDays", "sys.account.chrtype"];
        var rows = await db.SysConfigs.Where(c => keys.Contains(c.ConfigKey)).ToListAsync(ct);
        if (rows.Count == 0) return;

        if (!await db.SysLoginPolicies.AnyAsync(ct))
        {
            string? V(string key) => rows.FirstOrDefault(r => r.ConfigKey == key)?.ConfigValue;
            var policy = new LoginPolicy
            {
                CaptchaEnabled = !string.Equals(V("sys.account.captchaEnabled"), "false", StringComparison.OrdinalIgnoreCase),
                RegisterEnabled = string.Equals(V("sys.account.registerUser"), "true", StringComparison.OrdinalIgnoreCase),
                ForceChangeInitialPassword = V("sys.account.initPasswordModify") == "1",
                PasswordValidDays = int.TryParse(V("sys.account.passwordValidateDays"), out var days) && days is > 0 and <= 3650 ? days : 0,
            };
            if (!string.IsNullOrEmpty(V("sys.user.initPassword"))) policy.InitialPassword = V("sys.user.initPassword")!;
            switch (V("sys.account.chrtype"))
            {
                case "1": policy.RequireDigit = true; break;
                case "2": policy.RequireLetter = true; break;
                case "3": policy.RequireLetter = policy.RequireDigit = true; break;
                case "4": policy.RequireLetter = policy.RequireDigit = policy.RequireSpecial = true; break;
            }
            // 舊的初始密碼可能不符合舊的字元範圍（舊版沒有真正檢查）。照搬規則，不替管理員改密碼；
            // 管理員打開「登入原則」頁儲存時會被要求把初始密碼改成合規的。

            db.SysLoginPolicies.Add(new SysLoginPolicy
            {
                TenantId = TenantConstants.DefaultTenantId, PolicyJson = policy.ToJson(),
                CreateBy = "admin", CreateTime = DateTime.UtcNow, Remark = "由舊版參數設定搬遷"
            });
        }
        db.SysConfigs.RemoveRange(rows);
        await db.SaveChangesAsync(ct);
    }

    private static SysMenu[] LoginPolicyMenus(DateTime now)
    {
        SysMenu M(long id, string name, long parent, int order, string path, string? comp, string type, string perms, string icon) => new()
        {
            MenuId = id, MenuName = name, ParentId = parent, OrderNum = order, Path = path, Component = comp, Query = "", RouteName = "",
            IsFrame = 1, IsCache = 0, MenuType = type, Visible = "0", Status = "0", Perms = perms, Icon = icon,
            CreateBy = "admin", CreateTime = now, Remark = type == "C" ? "不需要請停用，勿刪除" : ""
        };
        return
        [
            M(LoginPolicyMenuId, "登入原則", 1, 11, "loginPolicy", "system/loginPolicy/index", "C", "system:loginPolicy:query", "lock"),
            M(1110, "登入原則查詢", LoginPolicyMenuId, 1, "", "", "F", "system:loginPolicy:query", "#"),
            M(1111, "登入原則修改", LoginPolicyMenuId, 2, "", "", "F", "system:loginPolicy:edit", "#"),
        ];
    }

    /// <summary>補進缺少的選單；有實際補進去回傳 true。</summary>
    private static async Task<bool> AddMenusIfMissingAsync(MarkKeDbContext db, long menuId, string perms, long parentId,
        Func<DateTime, SysMenu[]> build, CancellationToken ct)
    {
        if (await db.SysMenus.AnyAsync(m => m.MenuId == menuId || m.Perms == perms, ct)) return false;

        // 父層不存在（被刪除或改過）就不補，交給管理員自行處理
        if (!await db.SysMenus.AnyAsync(m => m.MenuId == parentId, ct)) return false;

        var menus = build(DateTime.UtcNow);
        await InsertWithIdentityAsync(db, "sys_menu", async () =>
        {
            db.SysMenus.AddRange(menus);
            await db.SaveChangesAsync(ct);
        }, ct);

        var roleIds = await db.SysRoleMenus.Where(rm => rm.MenuId == 112).Select(rm => rm.RoleId).Distinct().ToListAsync(ct);
        foreach (var roleId in roleIds)
            foreach (var m in menus)
                db.SysRoleMenus.Add(new SysRoleMenu { RoleId = roleId, MenuId = m.MenuId });
        await db.SaveChangesAsync(ct);
        return true;
    }

    private static SysMenu[] TenantMenus(DateTime now)
    {
        SysMenu M(long id, string name, long parent, int order, string path, string? comp, string type, string perms, string icon) => new()
        {
            MenuId = id, MenuName = name, ParentId = parent, OrderNum = order, Path = path, Component = comp, Query = "", RouteName = "",
            IsFrame = 1, IsCache = 0, MenuType = type, Visible = "0", Status = "0", Perms = perms, Icon = icon,
            CreateBy = "admin", CreateTime = now, Remark = type == "C" ? "不需要請停用，勿刪除" : ""
        };
        return
        [
            M(TenantMenuId, "租戶管理", 1, 10, "tenant", "system/tenant/index", "C", "system:tenant:list", "international"),
            M(1100, "租戶查詢", TenantMenuId, 1, "", "", "F", "system:tenant:query", "#"),
            M(1101, "租戶新增", TenantMenuId, 2, "", "", "F", "system:tenant:add", "#"),
            M(1102, "租戶修改", TenantMenuId, 3, "", "", "F", "system:tenant:edit", "#"),
            M(1103, "租戶刪除", TenantMenuId, 4, "", "", "F", "system:tenant:remove", "#"),
            M(1104, "重設租戶密碼", TenantMenuId, 5, "", "", "F", "system:tenant:resetPwd", "#"),
        ];
    }

    private static SysMenu HealthMenu(DateTime now) => new()
    {
        MenuId = HealthMenuId, MenuName = "健康狀態", ParentId = 2, OrderNum = 7,
        Path = "health", Component = "monitor/health/index", Query = "", RouteName = "",
        IsFrame = 1, IsCache = 0, MenuType = "C", Visible = "0", Status = "0",
        Perms = "monitor:health:list", Icon = "monitor", CreateBy = "admin", CreateTime = now, Remark = "不需要請停用，勿刪除"
    };

    private static async Task InsertWithIdentityAsync(MarkKeDbContext db, string tableName, Func<Task> action, CancellationToken ct)
    {
        if (db.Database.IsSqlServer())
        {
            // 資料表名稱是識別字，T-SQL 無法以參數傳入；此處只接受程式內寫死的名稱，仍加上白名單檢查以防日後被誤用。
            if (!System.Text.RegularExpressions.Regex.IsMatch(tableName, "^[A-Za-z_][A-Za-z0-9_]*$"))
                throw new ArgumentException($"不合法的資料表名稱：{tableName}", nameof(tableName));

            await using var tx = await db.Database.BeginTransactionAsync(ct);
#pragma warning disable EF1002 // 識別字已通過上方白名單驗證，無法參數化
            await db.Database.ExecuteSqlRawAsync($"SET IDENTITY_INSERT [{tableName}] ON;", ct);
            await action();
            await db.Database.ExecuteSqlRawAsync($"SET IDENTITY_INSERT [{tableName}] OFF;", ct);
#pragma warning restore EF1002
            await tx.CommitAsync(ct);
        }
        else
        {
            await action();
        }
    }

    private static List<SysMenu> BuildSeedMenus(DateTime now)
    {
        SysMenu M(long id, string name, long parent, int order, string path, string? comp, string type, string perms, string icon, int isFrame = 1) =>
            new()
            {
                MenuId = id, MenuName = name, ParentId = parent, OrderNum = order,
                Path = path, Component = comp, Query = "", RouteName = "",
                IsFrame = isFrame, IsCache = 0, MenuType = type, Visible = "0", Status = "0",
                Perms = perms, Icon = icon, CreateBy = "admin", CreateTime = now, Remark = ""
            };

        return
        [
            M(1, "系統管理", 0, 1, "system", null, "M", "", "system"),
            M(2, "系統監控", 0, 2, "monitor", null, "M", "", "monitor"),
            M(3, "系統工具", 0, 3, "tool", null, "M", "", "tool"),
            M(100, "使用者管理", 1, 1, "user", "system/user/index", "C", "system:user:list", "user"),
            M(101, "角色管理", 1, 2, "role", "system/role/index", "C", "system:role:list", "peoples"),
            M(102, "選單管理", 1, 3, "menu", "system/menu/index", "C", "system:menu:list", "tree-table"),
            M(103, "部門管理", 1, 4, "dept", "system/dept/index", "C", "system:dept:list", "tree"),
            M(104, "職位管理", 1, 5, "post", "system/post/index", "C", "system:post:list", "post"),
            M(105, "字典管理", 1, 6, "dict", "system/dict/index", "C", "system:dict:list", "dict"),
            M(106, "參數設定", 1, 7, "config", "system/config/index", "C", "system:config:list", "edit"),
            M(107, "通知公告", 1, 8, "notice", "system/notice/index", "C", "system:notice:list", "message"),
            M(108, "日誌管理", 1, 9, "log", "", "M", "", "log"),

            M(109, "線上使用者", 2, 1, "online", "monitor/online/index", "C", "monitor:online:list", "online"),
            M(110, "排程任務", 2, 2, "job", "monitor/job/index", "C", "monitor:job:list", "job"),
            M(112, "伺服器監控", 2, 4, "server", "monitor/server/index", "C", "monitor:server:list", "server"),
            M(113, "快取監控", 2, 5, "cache", "monitor/cache/index", "C", "monitor:cache:list", "redis"),
            M(114, "快取列表", 2, 6, "cacheList", "monitor/cache/list", "C", "monitor:cache:list", "redis-list"),
            M(HealthMenuId, "健康狀態", 2, 7, "health", "monitor/health/index", "C", "monitor:health:list", "monitor"),

            M(115, "表單建置器", 3, 1, "build", "tool/build/index", "C", "tool:build:list", "build"),
            M(116, "程式碼產生", 3, 2, "gen", "tool/gen/index", "C", "tool:gen:list", "code"),
            M(117, "系統介面", 3, 3, "swagger", "tool/swagger/index", "C", "tool:swagger:list", "swagger"),

            M(TenantMenuId, "租戶管理", 1, 10, "tenant", "system/tenant/index", "C", "system:tenant:list", "international"),
            M(1100, "租戶查詢", TenantMenuId, 1, "", "", "F", "system:tenant:query", "#"),
            M(1101, "租戶新增", TenantMenuId, 2, "", "", "F", "system:tenant:add", "#"),
            M(1102, "租戶修改", TenantMenuId, 3, "", "", "F", "system:tenant:edit", "#"),
            M(1103, "租戶刪除", TenantMenuId, 4, "", "", "F", "system:tenant:remove", "#"),
            M(1104, "重設租戶密碼", TenantMenuId, 5, "", "", "F", "system:tenant:resetPwd", "#"),

            M(LoginPolicyMenuId, "登入原則", 1, 11, "loginPolicy", "system/loginPolicy/index", "C", "system:loginPolicy:query", "lock"),
            M(1110, "登入原則查詢", LoginPolicyMenuId, 1, "", "", "F", "system:loginPolicy:query", "#"),
            M(1111, "登入原則修改", LoginPolicyMenuId, 2, "", "", "F", "system:loginPolicy:edit", "#"),

            M(500, "操作日誌", 108, 1, "operlog", "monitor/operlog/index", "C", "monitor:operlog:list", "form"),
            M(501, "登入紀錄", 108, 2, "logininfor", "monitor/logininfor/index", "C", "monitor:logininfor:list", "logininfor"),

            M(1000, "使用者查詢", 100, 1, "", "", "F", "system:user:query", "#"),
            M(1001, "使用者新增", 100, 2, "", "", "F", "system:user:add", "#"),
            M(1002, "使用者修改", 100, 3, "", "", "F", "system:user:edit", "#"),
            M(1003, "使用者刪除", 100, 4, "", "", "F", "system:user:remove", "#"),
            M(1004, "使用者匯出", 100, 5, "", "", "F", "system:user:export", "#"),
            M(1005, "使用者匯入", 100, 6, "", "", "F", "system:user:import", "#"),
            M(1006, "重設密碼", 100, 7, "", "", "F", "system:user:resetPwd", "#"),

            M(1007, "角色查詢", 101, 1, "", "", "F", "system:role:query", "#"),
            M(1008, "角色新增", 101, 2, "", "", "F", "system:role:add", "#"),
            M(1009, "角色修改", 101, 3, "", "", "F", "system:role:edit", "#"),
            M(1010, "角色刪除", 101, 4, "", "", "F", "system:role:remove", "#"),
            M(1011, "角色匯出", 101, 5, "", "", "F", "system:role:export", "#"),

            M(1012, "選單查詢", 102, 1, "", "", "F", "system:menu:query", "#"),
            M(1013, "選單新增", 102, 2, "", "", "F", "system:menu:add", "#"),
            M(1014, "選單修改", 102, 3, "", "", "F", "system:menu:edit", "#"),
            M(1015, "選單刪除", 102, 4, "", "", "F", "system:menu:remove", "#"),

            M(1016, "部門查詢", 103, 1, "", "", "F", "system:dept:query", "#"),
            M(1017, "部門新增", 103, 2, "", "", "F", "system:dept:add", "#"),
            M(1018, "部門修改", 103, 3, "", "", "F", "system:dept:edit", "#"),
            M(1019, "部門刪除", 103, 4, "", "", "F", "system:dept:remove", "#"),

            M(1020, "職位查詢", 104, 1, "", "", "F", "system:post:query", "#"),
            M(1021, "職位新增", 104, 2, "", "", "F", "system:post:add", "#"),
            M(1022, "職位修改", 104, 3, "", "", "F", "system:post:edit", "#"),
            M(1023, "職位刪除", 104, 4, "", "", "F", "system:post:remove", "#"),
            M(1024, "職位匯出", 104, 5, "", "", "F", "system:post:export", "#"),

            M(1025, "字典查詢", 105, 1, "#", "", "F", "system:dict:query", "#"),
            M(1026, "字典新增", 105, 2, "#", "", "F", "system:dict:add", "#"),
            M(1027, "字典修改", 105, 3, "#", "", "F", "system:dict:edit", "#"),
            M(1028, "字典刪除", 105, 4, "#", "", "F", "system:dict:remove", "#"),
            M(1029, "字典匯出", 105, 5, "#", "", "F", "system:dict:export", "#"),

            M(1030, "參數查詢", 106, 1, "#", "", "F", "system:config:query", "#"),
            M(1031, "參數新增", 106, 2, "#", "", "F", "system:config:add", "#"),
            M(1032, "參數修改", 106, 3, "#", "", "F", "system:config:edit", "#"),
            M(1033, "參數刪除", 106, 4, "#", "", "F", "system:config:remove", "#"),
            M(1034, "參數匯出", 106, 5, "#", "", "F", "system:config:export", "#"),

            M(1035, "公告查詢", 107, 1, "#", "", "F", "system:notice:query", "#"),
            M(1036, "公告新增", 107, 2, "#", "", "F", "system:notice:add", "#"),
            M(1037, "公告修改", 107, 3, "#", "", "F", "system:notice:edit", "#"),
            M(1038, "公告刪除", 107, 4, "#", "", "F", "system:notice:remove", "#"),

            M(1039, "操作查詢", 500, 1, "#", "", "F", "monitor:operlog:query", "#"),
            M(1040, "操作刪除", 500, 2, "#", "", "F", "monitor:operlog:remove", "#"),
            M(1041, "日誌匯出", 500, 3, "#", "", "F", "monitor:operlog:export", "#"),

            M(1042, "登入查詢", 501, 1, "#", "", "F", "monitor:logininfor:query", "#"),
            M(1043, "登入刪除", 501, 2, "#", "", "F", "monitor:logininfor:remove", "#"),
            M(1044, "日誌匯出", 501, 3, "#", "", "F", "monitor:logininfor:export", "#"),
            M(1045, "帳號解鎖", 501, 4, "#", "", "F", "monitor:logininfor:unlock", "#"),

            M(1046, "線上查詢", 109, 1, "#", "", "F", "monitor:online:query", "#"),
            M(1047, "批次強退", 109, 2, "#", "", "F", "monitor:online:batchLogout", "#"),
            M(1048, "單筆強退", 109, 3, "#", "", "F", "monitor:online:forceLogout", "#"),

            M(1049, "任務查詢", 110, 1, "#", "", "F", "monitor:job:query", "#"),
            M(1050, "任務新增", 110, 2, "#", "", "F", "monitor:job:add", "#"),
            M(1051, "任務修改", 110, 3, "#", "", "F", "monitor:job:edit", "#"),
            M(1052, "任務刪除", 110, 4, "#", "", "F", "monitor:job:remove", "#"),
            M(1053, "狀態修改", 110, 5, "#", "", "F", "monitor:job:changeStatus", "#"),
            M(1054, "任務匯出", 110, 6, "#", "", "F", "monitor:job:export", "#"),

            M(1055, "產生查詢", 116, 1, "#", "", "F", "tool:gen:query", "#"),
            M(1056, "產生修改", 116, 2, "#", "", "F", "tool:gen:edit", "#"),
            M(1057, "產生刪除", 116, 3, "#", "", "F", "tool:gen:remove", "#"),
            M(1058, "匯入資料表", 116, 4, "#", "", "F", "tool:gen:import", "#"),
            M(1059, "預覽程式碼", 116, 5, "#", "", "F", "tool:gen:preview", "#"),
            M(1060, "產生程式碼", 116, 6, "#", "", "F", "tool:gen:code", "#")
        ];
    }
}
