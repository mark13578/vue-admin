using System.Net.Http.Json;
using System.Text.Json;

namespace MarkKe.Tests;

public class ApiTests : IClassFixture<ApiFactory>
{
    private readonly ApiFactory _factory;
    public ApiTests(ApiFactory factory) => _factory = factory;

    private static async Task<JsonElement> J(HttpResponseMessage r) => await r.Content.ReadFromJsonAsync<JsonElement>();

    [Fact]
    public async Task Unauthenticated_request_is_rejected()
    {
        var client = _factory.CreateClient();
        var r = await client.GetAsync("/system/user/list");
        var body = await r.Content.ReadAsStringAsync();
        Assert.True(r.StatusCode == global::System.Net.HttpStatusCode.Unauthorized || body.Contains("401"), body);
    }

    [Fact]
    public async Task Login_and_getInfo_work()
    {
        var c = await _factory.CreateAdminClientAsync();
        var j = await J(await c.GetAsync("/getInfo"));
        Assert.Equal(200, j.GetProperty("code").GetInt32());
        Assert.Equal("admin", j.GetProperty("user").GetProperty("userName").GetString());
    }

    // 回歸測試：列表端點不可因實體預設值而隱含篩選條件
    [Theory]
    [InlineData("/system/config/list", 9)]
    [InlineData("/monitor/job/list", 3)]
    public async Task List_without_filters_returns_all_seeded_rows(string url, int expected)
    {
        var c = await _factory.CreateAdminClientAsync();
        var j = await J(await c.GetAsync(url));
        Assert.Equal(expected, j.GetProperty("total").GetInt32());
    }

    [Fact]
    public async Task Explicit_filter_still_applies()
    {
        var c = await _factory.CreateAdminClientAsync();
        var all = (await J(await c.GetAsync("/system/config/list"))).GetProperty("total").GetInt32();
        var y = (await J(await c.GetAsync("/system/config/list?configType=Y"))).GetProperty("total").GetInt32();
        var n = (await J(await c.GetAsync("/system/config/list?configType=N"))).GetProperty("total").GetInt32();
        Assert.Equal(all, y + n);
        Assert.True(y > 0);
    }

    [Fact]
    public async Task Disabled_user_is_listed_and_insert_defaults_are_applied()
    {
        var c = await _factory.CreateAdminClientAsync();
        var add = await J(await c.PostAsJsonAsync("/system/user", new { userName = "dis_user", nickName = "停用者", password = "Abc12345", status = "1" }));
        Assert.Equal(200, add.GetProperty("code").GetInt32());

        var add2 = await J(await c.PostAsJsonAsync("/system/user", new { userName = "def_user", nickName = "預設者", password = "Abc12345" }));
        Assert.Equal(200, add2.GetProperty("code").GetInt32());

        var rows = (await J(await c.GetAsync("/system/user/list"))).GetProperty("rows").EnumerateArray().ToList();
        var dis = rows.Single(r => r.GetProperty("userName").GetString() == "dis_user");
        var def = rows.Single(r => r.GetProperty("userName").GetString() == "def_user");
        Assert.Equal("1", dis.GetProperty("status").GetString());
        Assert.Equal("0", def.GetProperty("status").GetString()); // 新增時補上預設值
    }

    [Fact]
    public async Task Post_crud_roundtrip()
    {
        var c = await _factory.CreateAdminClientAsync();
        Assert.Equal(200, (await J(await c.PostAsJsonAsync("/system/post", new { postCode = "t1", postName = "測試岗位", postSort = 9 }))).GetProperty("code").GetInt32());

        var rows = (await J(await c.GetAsync("/system/post/list?postCode=t1"))).GetProperty("rows");
        Assert.Equal(1, rows.GetArrayLength());
        var id = rows[0].GetProperty("postId").GetInt64();
        Assert.Equal("0", rows[0].GetProperty("status").GetString());

        Assert.Equal(200, (await J(await c.PutAsJsonAsync("/system/post", new { postId = id, postCode = "t1", postName = "改名", postSort = 9, status = "0" }))).GetProperty("code").GetInt32());
        var got = await J(await c.GetAsync($"/system/post/{id}"));
        Assert.Equal("改名", got.GetProperty("data").GetProperty("postName").GetString());

        Assert.Equal(200, (await J(await c.DeleteAsync($"/system/post/{id}"))).GetProperty("code").GetInt32());
        Assert.Equal(0, (await J(await c.GetAsync("/system/post/list?postCode=t1"))).GetProperty("rows").GetArrayLength());
    }

    [Fact]
    public async Task Config_crud_roundtrip_and_default_type()
    {
        var c = await _factory.CreateAdminClientAsync();
        Assert.Equal(200, (await J(await c.PostAsJsonAsync("/system/config", new { configName = "測試參數", configKey = "test.key", configValue = "v1" }))).GetProperty("code").GetInt32());
        var row = (await J(await c.GetAsync("/system/config/list?configKey=test.key"))).GetProperty("rows")[0];
        Assert.Equal("N", row.GetProperty("configType").GetString());
        var id = row.GetProperty("configId").GetInt32();
        Assert.Equal(200, (await J(await c.DeleteAsync($"/system/config/{id}"))).GetProperty("code").GetInt32());
    }

    [Fact]
    public async Task Cannot_delete_super_admin()
    {
        var c = await _factory.CreateAdminClientAsync();
        var r = await c.DeleteAsync("/system/user/1");
        var body = await r.Content.ReadAsStringAsync();
        Assert.DoesNotContain("\"code\":200", body);
    }
}
