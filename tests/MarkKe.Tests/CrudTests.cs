using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace MarkKe.Tests;

public class CrudTests : IClassFixture<ApiFactory>
{
    private readonly ApiFactory _factory;
    public CrudTests(ApiFactory factory) => _factory = factory;

    private static async Task<JsonElement> J(HttpResponseMessage r) => await r.Content.ReadFromJsonAsync<JsonElement>();
    private static int Code(JsonElement j) => j.GetProperty("code").GetInt32();
    private static async Task Ok(Task<HttpResponseMessage> t) { var j = await J(await t); Assert.True(Code(j) == 200, j.ToString()); }
    private static async Task Fails(Task<HttpResponseMessage> t) { var j = await J(await t); Assert.True(Code(j) != 200, "預期失敗但成功：" + j); }

    private static async Task<JsonElement> Rows(HttpClient c, string url) => (await J(await c.GetAsync(url))).GetProperty("rows");

    private static async Task<long> FindId(HttpClient c, string url, string idProp) =>
        (await Rows(c, url))[0].GetProperty(idProp).GetInt64();

    // ---------- 部門 ----------
    [Fact]
    public async Task Dept_crud_and_delete_rules()
    {
        var c = await _factory.CreateAdminClientAsync();
        await Ok(c.PostAsJsonAsync("/system/dept", new { parentId = 100, deptName = "測試部A", orderNum = 9 }));
        var a = (await J(await c.GetAsync("/system/dept/list?deptName=測試部A"))).GetProperty("data")[0];
        var aId = a.GetProperty("deptId").GetInt64();
        Assert.Equal("0", a.GetProperty("status").GetString());
        Assert.StartsWith("0,100", a.GetProperty("ancestors").GetString());

        await Fails(c.PostAsJsonAsync("/system/dept", new { parentId = 100, deptName = "測試部A" })); // 同層名稱重複

        await Ok(c.PostAsJsonAsync("/system/dept", new { parentId = aId, deptName = "測試部A-1", orderNum = 1 }));
        await Fails(c.DeleteAsync($"/system/dept/{aId}")); // 有子部門不可刪

        await Ok(c.PutAsJsonAsync("/system/dept", new { deptId = aId, parentId = 100, deptName = "測試部A改", orderNum = 9, status = "0" }));
        Assert.Equal("測試部A改", (await J(await c.GetAsync($"/system/dept/{aId}"))).GetProperty("data").GetProperty("deptName").GetString());

        var child = (await J(await c.GetAsync("/system/dept/list?deptName=測試部A-1"))).GetProperty("data")[0].GetProperty("deptId").GetInt64();
        await Ok(c.DeleteAsync($"/system/dept/{child}"));
        await Ok(c.DeleteAsync($"/system/dept/{aId}"));
    }

    // ---------- 選單 ----------
    [Fact]
    public async Task Menu_crud_and_delete_rules()
    {
        var c = await _factory.CreateAdminClientAsync();
        await Ok(c.PostAsJsonAsync("/system/menu", new { parentId = 0, menuName = "測試目錄", menuType = "M", orderNum = 99, path = "testdir" }));
        var m = (await J(await c.GetAsync("/system/menu/list?menuName=測試目錄"))).GetProperty("data")[0];
        var id = m.GetProperty("menuId").GetInt64();
        Assert.Equal("0", m.GetProperty("status").GetString());
        Assert.Equal("0", m.GetProperty("visible").GetString());

        await Fails(c.PostAsJsonAsync("/system/menu", new { parentId = 0, menuName = "測試目錄", menuType = "M", path = "dup" }));

        await Ok(c.PostAsJsonAsync("/system/menu", new { parentId = id, menuName = "測試按鈕", menuType = "F", orderNum = 1, perms = "test:btn:run" }));
        await Fails(c.DeleteAsync($"/system/menu/{id}")); // 有子選單

        await Ok(c.PutAsJsonAsync("/system/menu", new { menuId = id, parentId = 0, menuName = "測試目錄改", menuType = "M", orderNum = 99, path = "testdir", status = "0", visible = "0" }));
        Assert.Equal("測試目錄改", (await J(await c.GetAsync($"/system/menu/{id}"))).GetProperty("data").GetProperty("menuName").GetString());

        var childId = (await J(await c.GetAsync("/system/menu/list?menuName=測試按鈕"))).GetProperty("data")[0].GetProperty("menuId").GetInt64();
        await Ok(c.DeleteAsync($"/system/menu/{childId}"));
        await Ok(c.DeleteAsync($"/system/menu/{id}"));
    }

    // ---------- 字典 ----------
    [Fact]
    public async Task Dict_type_and_data_crud()
    {
        var c = await _factory.CreateAdminClientAsync();
        await Ok(c.PostAsJsonAsync("/system/dict/type", new { dictName = "測試字典", dictType = "test_dict" }));
        var typeId = await FindId(c, "/system/dict/type/list?dictType=test_dict", "dictId");
        await Fails(c.PostAsJsonAsync("/system/dict/type", new { dictName = "測試字典2", dictType = "test_dict" })); // 類型重複

        await Ok(c.PostAsJsonAsync("/system/dict/data", new { dictType = "test_dict", dictLabel = "甲", dictValue = "1", dictSort = 1 }));
        await Ok(c.PostAsJsonAsync("/system/dict/data", new { dictType = "test_dict", dictLabel = "乙", dictValue = "2", dictSort = 2 }));

        var byType = (await J(await c.GetAsync("/system/dict/data/type/test_dict"))).GetProperty("data");
        Assert.Equal(2, byType.GetArrayLength());

        var dataId = await FindId(c, "/system/dict/data/list?dictType=test_dict&dictLabel=甲", "dictCode");
        await Ok(c.PutAsJsonAsync("/system/dict/data", new { dictCode = dataId, dictType = "test_dict", dictLabel = "甲改", dictValue = "1", dictSort = 1, status = "0" }));
        Assert.Equal("甲改", (await J(await c.GetAsync($"/system/dict/data/{dataId}"))).GetProperty("data").GetProperty("dictLabel").GetString());

        var allCodes = string.Join(",", (await Rows(c, "/system/dict/data/list?dictType=test_dict")).EnumerateArray().Select(r => r.GetProperty("dictCode").GetInt64()));
        await Ok(c.DeleteAsync($"/system/dict/data/{allCodes}"));
        await Ok(c.DeleteAsync($"/system/dict/type/{typeId}"));
    }

    // ---------- 角色 ----------
    [Fact]
    public async Task Role_crud_status_and_rules()
    {
        var c = await _factory.CreateAdminClientAsync();
        await Ok(c.PostAsJsonAsync("/system/role", new { roleName = "測試角色", roleKey = "test_role", roleSort = 5, menuIds = new long[] { 1 } }));
        var role = (await Rows(c, "/system/role/list?roleName=測試角色"))[0];
        var id = role.GetProperty("roleId").GetInt64();
        Assert.Equal("0", role.GetProperty("status").GetString());

        await Fails(c.PostAsJsonAsync("/system/role", new { roleName = "測試角色", roleKey = "other_key", roleSort = 6 }));
        await Fails(c.PostAsJsonAsync("/system/role", new { roleName = "另一個", roleKey = "test_role", roleSort = 6 }));

        await Ok(c.PutAsJsonAsync("/system/role", new { roleId = id, roleName = "測試角色改", roleKey = "test_role", roleSort = 5, status = "0", menuIds = new long[] { 1, 100 } }));
        Assert.Equal("測試角色改", (await J(await c.GetAsync($"/system/role/{id}"))).GetProperty("data").GetProperty("roleName").GetString());

        await Ok(c.PutAsJsonAsync("/system/role/changeStatus", new { roleId = id, status = "1" }));
        var stopped = (await Rows(c, "/system/role/list?roleName=測試角色改"))[0];
        Assert.Equal("1", stopped.GetProperty("status").GetString()); // 停用後仍可在列表看到

        await Ok(c.PutAsJsonAsync("/system/role/dataScope", new { roleId = id, roleName = "測試角色改", roleKey = "test_role", dataScope = "2", deptIds = new long[] { 100, 101 } }));

        await Fails(c.DeleteAsync("/system/role/1"));  // 不可刪超級管理員角色
        await Fails(c.PutAsJsonAsync("/system/role/changeStatus", new { roleId = 1, status = "1" }));

        await Ok(c.DeleteAsync($"/system/role/{id}"));
        Assert.Equal(0, (await Rows(c, "/system/role/list?roleName=測試角色改")).GetArrayLength());
    }

    // ---------- 使用者 ----------
    [Fact]
    public async Task User_crud_status_resetpwd_and_uniqueness()
    {
        var c = await _factory.CreateAdminClientAsync();
        await Ok(c.PostAsJsonAsync("/system/user", new
        {
            userName = "crud_user", nickName = "CRUD", password = "Abc12345", deptId = 103,
            phonenumber = "0987000111", email = "crud@example.com", postIds = new long[] { 1 }
        }));
        var u = (await Rows(c, "/system/user/list?userName=crud_user"))[0];
        var id = u.GetProperty("userId").GetInt64();

        await Fails(c.PostAsJsonAsync("/system/user", new { userName = "crud_user", nickName = "x", password = "Abc12345" }));
        await Fails(c.PostAsJsonAsync("/system/user", new { userName = "crud_user2", nickName = "x", password = "Abc12345", phonenumber = "0987000111" }));
        await Fails(c.PostAsJsonAsync("/system/user", new { userName = "crud_user3", nickName = "x", password = "Abc12345", email = "crud@example.com" }));

        await Ok(c.PutAsJsonAsync("/system/user", new { userId = id, userName = "crud_user", nickName = "已修改", deptId = 103, phonenumber = "0987000111", email = "crud@example.com", status = "0", postIds = new long[] { 2 } }));
        var info = (await J(await c.GetAsync($"/system/user/{id}"))).GetProperty("data");
        Assert.Equal("已修改", info.GetProperty("nickName").GetString());

        // 停用 -> 無法登入；啟用後可登入；重設密碼後新密碼可用
        await Ok(c.PutAsJsonAsync("/system/user/changeStatus", new { userId = id, status = "1" }));
        Assert.NotEqual(200, Code(await J(await _factory.CreateClient().PostAsJsonAsync("/login", new { username = "crud_user", password = "Abc12345", code = "", uuid = "" }))));
        await Ok(c.PutAsJsonAsync("/system/user/changeStatus", new { userId = id, status = "0" }));
        Assert.Equal(200, Code(await J(await _factory.CreateClient().PostAsJsonAsync("/login", new { username = "crud_user", password = "Abc12345", code = "", uuid = "" }))));
        await Ok(c.PutAsJsonAsync("/system/user/resetPwd", new { userId = id, password = "NewPass999" }));
        Assert.NotEqual(200, Code(await J(await _factory.CreateClient().PostAsJsonAsync("/login", new { username = "crud_user", password = "Abc12345", code = "", uuid = "" }))));
        Assert.Equal(200, Code(await J(await _factory.CreateClient().PostAsJsonAsync("/login", new { username = "crud_user", password = "NewPass999", code = "", uuid = "" }))));

        // 超級管理員保護
        await Fails(c.PutAsJsonAsync("/system/user/changeStatus", new { userId = 1, status = "1" }));
        await Fails(c.PutAsJsonAsync("/system/user/resetPwd", new { userId = 1, password = "hack" }));

        await Ok(c.DeleteAsync($"/system/user/{id}"));
        Assert.Equal(0, (await Rows(c, "/system/user/list?userName=crud_user")).GetArrayLength()); // 軟刪除後不顯示
    }

    // ---------- 角色指派 & 權限控管 ----------
    [Fact]
    public async Task Role_assignment_and_permission_enforcement()
    {
        var admin = await _factory.CreateAdminClientAsync();

        // 找出「職位查詢」選單，建立只擁有該權限的角色
        var menus = (await J(await admin.GetAsync("/system/menu/list?menuName=職位查詢"))).GetProperty("data");
        Assert.True(menus.GetArrayLength() > 0, "找不到「職位查詢」選單");
        var listMenu = menus.EnumerateArray().First(m => m.TryGetProperty("perms", out var p) && p.GetString() == "system:post:query");
        var parent = listMenu.GetProperty("parentId").GetInt64();
        await Ok(admin.PostAsJsonAsync("/system/role", new { roleName = "職位檢視員", roleKey = "post_viewer", roleSort = 7, menuIds = new[] { parent, listMenu.GetProperty("menuId").GetInt64() } }));
        var roleId = await FindId(admin, "/system/role/list?roleName=職位檢視員", "roleId");

        await Ok(admin.PostAsJsonAsync("/system/user", new { userName = "viewer", nickName = "檢視者", password = "Abc12345", deptId = 103 }));
        var userId = await FindId(admin, "/system/user/list?userName=viewer", "userId");

        // 指派角色
        await Ok(admin.PutAsync($"/system/user/authRole?userId={userId}&roleIds={roleId}", null));
        var auth = await J(await admin.GetAsync($"/system/user/authRole/{userId}"));
        Assert.Contains(auth.GetProperty("roles").EnumerateArray(), r => r.GetProperty("roleId").GetInt64() == roleId && r.GetProperty("flag").GetBoolean());

        // 已指派給使用者的角色不可刪
        await Fails(admin.DeleteAsync($"/system/role/{roleId}"));

        // 以該使用者登入：只有被授權的功能可用
        var vc = _factory.CreateClient();
        var login = await J(await vc.PostAsJsonAsync("/login", new { username = "viewer", password = "Abc12345", code = "", uuid = "" }));
        Assert.Equal(200, Code(login));
        vc.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", login.GetProperty("token").GetString());

        var info = await J(await vc.GetAsync("/getInfo"));
        var perms = info.GetProperty("permissions").EnumerateArray().Select(p => p.GetString()).ToList();
        Assert.Contains("system:post:query", perms);
        Assert.DoesNotContain("system:user:list", perms);

        var denied = await vc.GetAsync("/system/user/list");
        var deniedBody = await denied.Content.ReadAsStringAsync();
        Assert.True(denied.StatusCode == global::System.Net.HttpStatusCode.Forbidden || deniedBody.Contains("403"), "未授權的請求應被拒絕：" + deniedBody);

        // 取消指派後權限消失、角色可刪除
        await Ok(admin.PutAsync($"/system/user/authRole?userId={userId}", null));
        await Ok(admin.DeleteAsync($"/system/role/{roleId}"));
    }
}
