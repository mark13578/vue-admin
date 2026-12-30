using Microsoft.EntityFrameworkCore;
using MarkKe.Data;
using MarkKe.Data.Entities;

namespace MarkKe.Tests;

/// <summary>
/// 連線與基本相容性的快速檢查。驗證其他資料庫時先跑這組（<c>--filter DatabaseSmokeTests</c>）：
/// 連不上、權限不足、提供者設定錯誤都會在這裡立刻失敗，不必等整套測試逐一逾時。
/// 預設（SQLite）也會跑，當作基準。
/// </summary>
public class DatabaseSmokeTests
{
    [Fact]
    public async Task Tests_really_run_against_the_requested_provider()
    {
        using var target = TestDatabase.Create();
        await using var db = await target.OpenSeededAsync();

        var expected = TestDatabase.Provider switch
        {
            "sqlite" => "Sqlite",
            "mysql" => "MySql",
            "sqlserver" => "SqlServer",
            "postgresql" => "Npgsql",
            var p => p
        };
        // 防止「以為在測 MySQL，其實跑在 SQLite」
        Assert.Contains(expected, db.Database.ProviderName, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Fresh_database_is_created_and_seeded()
    {
        using var target = TestDatabase.Create();
        await using var db = await target.OpenSeededAsync();

        Assert.Equal(2, await db.SysUsers.CountAsync());
        Assert.Equal(10, await db.SysDepts.CountAsync());
        Assert.True(await db.SysMenus.CountAsync() >= 90);
        Assert.Equal("default", (await db.SysTenants.SingleAsync()).TenantCode);
        Assert.Equal(3, await db.SysJobs.CountAsync(j => j.TenantId == 1));

        // 再啟動一次（種子與升級流程重跑）不會出錯、不會重複
        await DatabaseSeeder.InitializeAsync(db);
        Assert.Equal(2, await db.SysUsers.CountAsync());
        Assert.Equal(1, await db.SysTenants.CountAsync());
    }

    [Fact]
    public async Task Text_time_and_keys_round_trip_correctly()
    {
        using var target = TestDatabase.Create();
        await using var db = await target.OpenSeededAsync();

        // 中文、表情符號、長文字（備註欄位 500 字）
        var remark = "測試🙂" + new string('字', 480);
        var created = new DateTime(2026, 12, 29, 3, 7, 49, DateTimeKind.Utc);
        db.SysTenants.Add(new SysTenant { TenantCode = "smoke", TenantName = "冒煙測試租戶", Status = "0", Remark = remark, CreateTime = created, ExpireTime = created.AddDays(30) });
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var t = await db.SysTenants.AsNoTracking().SingleAsync(x => x.TenantCode == "smoke");
        Assert.Equal("冒煙測試租戶", t.TenantName);
        Assert.Equal(remark, t.Remark);
        Assert.Equal(created, t.CreateTime);                       // 時間不能差時區或精度
        Assert.Equal(created.AddDays(30), t.ExpireTime);
        Assert.Equal(DateTimeKind.Utc, t.CreateTime!.Value.Kind);
        Assert.True(t.TenantId > 1);                                // 自動遞增從預設租戶（1）之後接下去，不會撞編號

        // 租戶代碼的唯一索引有效
        db.SysTenants.Add(new SysTenant { TenantCode = "smoke", TenantName = "重複", Status = "0" });
        await Assert.ThrowsAnyAsync<DbUpdateException>(() => db.SaveChangesAsync());
    }
}
