using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MarkKe.Data;

namespace MarkKe.Tests;

/// <summary>部門主管（使用者編號）：給簽核流程找「部門主管」用。</summary>
public class DeptLeaderTests : IClassFixture<ApiFactory>
{
    private readonly ApiFactory _f;
    public DeptLeaderTests(ApiFactory f) => _f = f;
    private static async Task<JsonElement> J(HttpResponseMessage r) => await r.Content.ReadFromJsonAsync<JsonElement>();

    [Fact]
    public async Task Leader_user_is_validated_and_keeps_the_display_name_in_sync()
    {
        var c = await _f.CreateAdminClientAsync();
        // 指定主管：負責人文字自動改成該使用者暱稱，傳來的文字被忽略
        Assert.Equal(200, (await J(await c.PostAsJsonAsync("/system/dept", new { parentId = 100, deptName = "有主管部", orderNum = 1, leader = "亂填", leaderUserId = 2 }))).GetProperty("code").GetInt32());
        var d = (await J(await c.GetAsync("/system/dept/list?deptName=有主管部"))).GetProperty("data")[0];
        Assert.Equal(2, d.GetProperty("leaderUserId").GetInt64());
        Assert.Equal("測試人員", d.GetProperty("leader").GetString());

        // 不存在的使用者
        var bad = await J(await c.PostAsJsonAsync("/system/dept", new { parentId = 100, deptName = "壞主管部", leaderUserId = 99999 }));
        Assert.Equal(500, bad.GetProperty("code").GetInt32());

        // 修改：換人、清空（清空後保留舊的負責人文字，不強制清掉）
        var id = d.GetProperty("deptId").GetInt64();
        Assert.Equal(200, (await J(await c.PutAsJsonAsync("/system/dept", new { deptId = id, parentId = 100, deptName = "有主管部", orderNum = 1, status = "0", leaderUserId = 1 }))).GetProperty("code").GetInt32());
        Assert.Equal("系統管理員", (await J(await c.GetAsync("/system/dept/" + id))).GetProperty("data").GetProperty("leader").GetString());
        Assert.Equal(200, (await J(await c.PutAsJsonAsync("/system/dept", new { deptId = id, parentId = 100, deptName = "有主管部", orderNum = 1, status = "0", leader = "外聘顧問" }))).GetProperty("code").GetInt32());
        var cleared = (await J(await c.GetAsync("/system/dept/" + id))).GetProperty("data");
        Assert.False(cleared.TryGetProperty("leaderUserId", out var v) && v.ValueKind == JsonValueKind.Number);
        Assert.Equal("外聘顧問", cleared.GetProperty("leader").GetString());
    }

    [Fact]
    public async Task Startup_adds_the_column_to_a_database_created_by_an_older_version()
    {
        using (var scope = _f.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<MarkKeDbContext>();
            await db.Database.ExecuteSqlRawAsync("ALTER TABLE sys_dept DROP COLUMN leader_user_id");   // 模擬舊版資料庫
            await Assert.ThrowsAnyAsync<Exception>(() => db.SysDepts.AsNoTracking().ToListAsync());

            await DatabaseSeeder.InitializeAsync(db);                                                     // 啟動時的建表／補欄位流程

            var depts = await db.SysDepts.AsNoTracking().ToListAsync();
            Assert.NotEmpty(depts);                                                                        // 舊資料還在
            Assert.All(depts.Where(d => d.DeptId >= 100 && d.DeptId <= 109), d => Assert.Null(d.LeaderUserId));   // 舊資料沒有主管
        }
    }
}
