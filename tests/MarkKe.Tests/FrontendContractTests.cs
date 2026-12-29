using System.Net.Http.Json;
using System.Text.Json;

namespace MarkKe.Tests;

/// <summary>前端（ui/）呼叫、但原本後端缺少的端點。</summary>
public class FrontendContractTests : IClassFixture<ApiFactory>
{
    private readonly ApiFactory _factory;
    public FrontendContractTests(ApiFactory factory) => _factory = factory;
    private static async Task<JsonElement> J(HttpResponseMessage r) => await r.Content.ReadFromJsonAsync<JsonElement>();

    [Fact]
    public async Task Notice_top_markRead_and_readUsers()
    {
        var c = await _factory.CreateAdminClientAsync();
        var top = await J(await c.GetAsync("/system/notice/listTop"));
        Assert.Equal(200, top.GetProperty("code").GetInt32());
        var items = top.GetProperty("data").EnumerateArray().ToList();
        Assert.NotEmpty(items);
        var unread = top.GetProperty("unreadCount").GetInt32();
        Assert.Equal(items.Count(i => !i.GetProperty("isRead").GetBoolean()), unread);

        var id = items[0].GetProperty("noticeId").GetInt32();
        Assert.Equal(200, (await J(await c.PostAsync($"/system/notice/markRead?noticeId={id}", null))).GetProperty("code").GetInt32());
        await c.PostAsync($"/system/notice/markRead?noticeId={id}", null); // 重複標記不應出錯或重複計數

        var top2 = await J(await c.GetAsync("/system/notice/listTop"));
        Assert.True(top2.GetProperty("data").EnumerateArray().First(i => i.GetProperty("noticeId").GetInt32() == id).GetProperty("isRead").GetBoolean());
        Assert.Equal(unread - 1, top2.GetProperty("unreadCount").GetInt32());

        var users = await J(await c.GetAsync($"/system/notice/readUsers/list?noticeId={id}&pageNum=1&pageSize=10"));
        Assert.Equal(1, users.GetProperty("total").GetInt32());
        Assert.Equal("admin", users.GetProperty("rows")[0].GetProperty("userName").GetString());

        var ids = string.Join(",", top2.GetProperty("data").EnumerateArray().Select(i => i.GetProperty("noticeId").GetInt32()));
        await c.PostAsync($"/system/notice/markReadAll?ids={ids}", null);
        Assert.Equal(0, (await J(await c.GetAsync("/system/notice/listTop"))).GetProperty("unreadCount").GetInt32());
    }

    [Fact]
    public async Task Dept_and_menu_updateSort()
    {
        var c = await _factory.CreateAdminClientAsync();
        var d = await J(await c.PutAsJsonAsync("/system/dept/updateSort", new { deptIds = "101,102", orderNums = "8,7" }));
        Assert.Equal(200, d.GetProperty("code").GetInt32());
        var depts = (await J(await c.GetAsync("/system/dept/list"))).GetProperty("data").EnumerateArray().ToList();
        Assert.Equal(8, depts.First(x => x.GetProperty("deptId").GetInt64() == 101).GetProperty("orderNum").GetInt32());
        Assert.Equal(7, depts.First(x => x.GetProperty("deptId").GetInt64() == 102).GetProperty("orderNum").GetInt32());

        var m = await J(await c.PutAsJsonAsync("/system/menu/updateSort", new { menuIds = "2,3", orderNums = "20,10" }));
        Assert.Equal(200, m.GetProperty("code").GetInt32());
        var menus = (await J(await c.GetAsync("/system/menu/list"))).GetProperty("data").EnumerateArray().ToList();
        Assert.Equal(20, menus.First(x => x.GetProperty("menuId").GetInt64() == 2).GetProperty("orderNum").GetInt32());

        var bad = await J(await c.PutAsJsonAsync("/system/dept/updateSort", new { deptIds = "101,102", orderNums = "1" }));
        Assert.NotEqual(200, bad.GetProperty("code").GetInt32());
    }

    [Fact]
    public async Task Avatar_upload_stores_file_and_rejects_bad_type()
    {
        var c = await _factory.CreateAdminClientAsync();
        var png = new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3 };

        using var ok = new MultipartFormDataContent { { new ByteArrayContent(png), "avatarfile", "a.png" } };
        var j = await J(await c.PostAsync("/system/user/profile/avatar", ok));
        Assert.Equal(200, j.GetProperty("code").GetInt32());
        var url = j.GetProperty("imgUrl").GetString()!;
        Assert.StartsWith("/profile/avatar/", url);
        Assert.Equal(png.Length, (await c.GetByteArrayAsync(url)).Length); // 靜態檔案可取回

        using var bad = new MultipartFormDataContent { { new ByteArrayContent(png), "avatarfile", "evil.exe" } };
        Assert.NotEqual(200, (await J(await c.PostAsync("/system/user/profile/avatar", bad))).GetProperty("code").GetInt32());
    }

    [Fact]
    public async Task Swagger_document_generates_and_ui_is_served_where_frontend_expects()
    {
        var c = _factory.CreateClient();
        var doc = await c.GetAsync("/swagger/v1/swagger.json");
        Assert.True(doc.IsSuccessStatusCode, await doc.Content.ReadAsStringAsync());
        Assert.Equal(200, (int)(await c.GetAsync("/swagger-ui/index.html")).StatusCode);
    }
}
