using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MarkKe.Common.Exceptions;
using MarkKe.Data;
using MarkKe.Dynamic;

namespace MarkKe.Tests;

/// <summary>描述式引擎：設計、發布（建表與選單）、增刪改查、搜尋、演進、樹表、主子表、規則與鉤子。</summary>
public class DynamicTests : IClassFixture<ApiFactory>, IDisposable
{
    private readonly ApiFactory _f;
    private readonly List<IDisposable> _hosts = new();
    private static int _seq;
    public DynamicTests(ApiFactory f) => _f = f;
    public void Dispose() { foreach (var h in _hosts) h.Dispose(); }

    private static async Task<JsonElement> J(HttpResponseMessage r) => await r.Content.ReadFromJsonAsync<JsonElement>();
    private static string Code(string p) => p + Interlocked.Increment(ref _seq);

    private async Task<(WebApplicationFactory<Program> App, HttpClient Admin)> Start(Action<IServiceCollection>? configure = null)
    {
        var app = _f.WithWebHostBuilder(b => b.ConfigureServices(s => configure?.Invoke(s)));
        _hosts.Add(app);
        return (app, await app.CreateAdminClientAsync2());
    }

    private static object F(string name, string label, string type = "string", object? extra = null)
    {
        var d = new Dictionary<string, object?> { ["name"] = name, ["label"] = label, ["type"] = type, ["inList"] = true, ["inForm"] = true };
        if (extra is not null) foreach (var p in extra.GetType().GetProperties()) d[p.Name] = p.GetValue(extra);
        return d;
    }

    private static async Task<long> Design(HttpClient admin, object form, bool publish = true)
    {
        var saved = await J(await admin.PostAsJsonAsync("/dyn/form", form));
        Assert.Equal(200, saved.GetProperty("code").GetInt32());
        var id = saved.GetProperty("data").GetProperty("formId").GetInt64();
        if (publish) { var pub = await J(await admin.PostAsync($"/dyn/form/{id}/publish", null)); Assert.True(pub.GetProperty("code").GetInt32() == 200, pub.ToString()); }
        return id;
    }

    private static async Task<string> Err(HttpResponseMessage r) { var j = await J(r); Assert.Equal(500, j.GetProperty("code").GetInt32()); return j.GetProperty("msg").GetString()!; }

    // ================================================================ 設計驗證
    [Fact]
    public async Task Design_validation_reports_every_problem()
    {
        var (_, admin) = await Start();
        var bad = new { code = "Bad Code", name = "", kind = "single", fields = new object[] { F("id", "編號"), F("a", ""), F("a", "重複"), F("sel", "選單", "select"), F("txt", "長文字", "text", new { unique = true }), F("Up", "大寫") } };
        var errs = (await J(await admin.PostAsJsonAsync("/dyn/form/validate", bad))).GetProperty("data").EnumerateArray().Select(e => e.GetString()!).ToList();
        Assert.Contains(errs, e => e.Contains("表單代碼"));
        Assert.Contains(errs, e => e.Contains("表單名稱"));
        Assert.Contains(errs, e => e.Contains("系統保留"));
        Assert.Contains(errs, e => e.Contains("重複"));
        Assert.Contains(errs, e => e.Contains("至少一個選項"));
        Assert.Contains(errs, e => e.Contains("不能設為唯一"));
        Assert.Contains(errs, e => e.Contains("名稱不正確"));

        var noFields = new { code = Code("nof"), name = "空", kind = "single", fields = Array.Empty<object>() };
        Assert.Contains("至少要有一個欄位", string.Join("|", (await J(await admin.PostAsJsonAsync("/dyn/form/validate", noFields))).GetProperty("data").EnumerateArray().Select(e => e.GetString())));

        // 草稿可存，發布才擋
        var code = Code("draft");
        var id = await Design(admin, new { code, name = "草稿", kind = "single", fields = new object[] { F("a", "甲", "select") } }, publish: false);
        Assert.Contains("設計有問題", await Err(await admin.PostAsync($"/dyn/form/{id}/publish", null)));
        Assert.Contains("尚未發布", await Err(await admin.GetAsync($"/dyn/data/{code}/list")));
    }

    // ================================================================ 增刪改查
    [Fact]
    public async Task Crud_search_sort_paging_and_validation()
    {
        var (app, admin) = await Start();
        var code = Code("ord");
        await Design(admin, new
        {
            code, name = "訂單", kind = "single", titleField = "title",
            fields = new object[]
            {
                F("title", "標題", "string", new { required = true, length = 20, inSearch = true, searchMode = "like", unique = true }),
                F("qty", "數量", "int", new { inSearch = true, searchMode = "range", sortable = true }),
                F("price", "單價", "decimal", new { scale = 2 }),
                F("due", "到期日", "date", new { inSearch = true, searchMode = "range" }),
                F("vip", "VIP", "bool"),
                F("kind", "種類", "select", new { inSearch = true, searchMode = "eq", options = new[] { new { value = "A", label = "甲" }, new { value = "B", label = "乙" } } }),
                F("note", "備註", "text")
            }
        });

        // 選單與權限在發布時建立
        using (var scope = app.Services.CreateScope())
        {
            var perms = await scope.ServiceProvider.GetRequiredService<MarkKeDbContext>().SysMenus.Where(m => m.Perms != null && m.Perms.StartsWith($"dyn:{code}:")).Select(m => m.Perms!).ToListAsync();
            Assert.Contains($"dyn:{code}:list", perms); Assert.Contains($"dyn:{code}:add", perms); Assert.Contains($"dyn:{code}:remove", perms);
        }

        async Task<long> Add(object row) { var r = await J(await admin.PostAsJsonAsync($"/dyn/data/{code}", row)); Assert.Equal(200, r.GetProperty("code").GetInt32()); return r.GetProperty("data").GetProperty("id").GetInt64(); }
        var a = await Add(new { title = "蘋果", qty = 5, price = 1.5, due = "2026-01-10", vip = true, kind = "A", note = "第一筆" });
        var b = await Add(new { title = "香蕉", qty = 20, price = "2.25", due = "2026-02-20", vip = false, kind = "B" });
        var c = await Add(new { title = "蘋果汁", qty = 50, due = "2026-03-30", kind = "A" });

        // 驗證訊息
        Assert.Contains("必填", await Err(await admin.PostAsJsonAsync($"/dyn/data/{code}", new { qty = 1 })));
        Assert.Contains("最長 20", await Err(await admin.PostAsJsonAsync($"/dyn/data/{code}", new { title = new string('x', 21) })));
        Assert.Contains("整數", await Err(await admin.PostAsJsonAsync($"/dyn/data/{code}", new { title = "x1", qty = "abc" })));
        Assert.Contains("日期", await Err(await admin.PostAsJsonAsync($"/dyn/data/{code}", new { title = "x2", due = "2026/1/1" })));
        Assert.Contains("有效的選項", await Err(await admin.PostAsJsonAsync($"/dyn/data/{code}", new { title = "x3", kind = "Z" })));
        Assert.Contains("相同的資料", await Err(await admin.PostAsJsonAsync($"/dyn/data/{code}", new { title = "蘋果" })));

        // 讀回（型別正確）
        var got = (await J(await admin.GetAsync($"/dyn/data/{code}/{a}"))).GetProperty("data");
        Assert.Equal("蘋果", got.GetProperty("title").GetString());
        Assert.Equal(5, got.GetProperty("qty").GetInt64());
        Assert.Equal(1.5m, got.GetProperty("price").GetDecimal());
        Assert.Equal("2026-01-10", got.GetProperty("due").GetString());
        Assert.True(got.GetProperty("vip").GetBoolean());
        Assert.Equal("admin", got.GetProperty("create_by").GetString());

        async Task<List<string>> Titles(string qs) => (await J(await admin.GetAsync($"/dyn/data/{code}/list?{qs}"))).GetProperty("rows").EnumerateArray().Select(r => r.GetProperty("title").GetString()!).ToList();
        Assert.Equal(["蘋果汁", "香蕉", "蘋果"], await Titles(""));                                  // 預設新的在前
        Assert.Equal(["蘋果汁", "蘋果"], await Titles("title=" + Uri.EscapeDataString("蘋果")));        // 包含
        Assert.Equal(["蘋果汁", "香蕉"], await Titles("qty_from=10"));                                 // 區間
        Assert.Equal(["香蕉"], await Titles("due_from=2026-02-01&due_to=2026-02-28"));
        Assert.Equal(["蘋果汁", "蘋果"], await Titles("kind=A"));
        Assert.Equal(["蘋果", "香蕉", "蘋果汁"], await Titles("orderBy=qty&isAsc=true"));
        Assert.Equal(["蘋果汁"], await Titles("pageNum=1&pageSize=1"));
        Assert.Equal(["香蕉"], await Titles("pageNum=2&pageSize=1"));
        Assert.Equal(3, (await J(await admin.GetAsync($"/dyn/data/{code}/list?pageSize=1"))).GetProperty("total").GetInt32());
        Assert.Empty(await Titles("title=" + Uri.EscapeDataString("100%")));                          // 萬用字元要跳脫

        // 修改、刪除
        Assert.Equal(200, (await J(await admin.PutAsJsonAsync($"/dyn/data/{code}/{b}", new { title = "香蕉（改）", qty = 21 }))).GetProperty("code").GetInt32());
        Assert.Equal("香蕉（改）", (await J(await admin.GetAsync($"/dyn/data/{code}/{b}"))).GetProperty("data").GetProperty("title").GetString());
        Assert.Equal(200, (await J(await admin.DeleteAsync($"/dyn/data/{code}/{a},{c}"))).GetProperty("code").GetInt32());
        Assert.Equal(["香蕉（改）"], await Titles(""));
        Assert.Contains("不存在", await Err(await admin.GetAsync($"/dyn/data/{code}/{a}")));

        // 沒登入、沒權限
        Assert.Equal(401, (await J(await app.CreateClient().GetAsync($"/dyn/data/{code}/list"))).GetProperty("code").GetInt32());
    }

    // ================================================================ 演進：只新增、不改型別
    [Fact]
    public async Task Republishing_adds_columns_keeps_data_and_rejects_type_changes()
    {
        var (_, admin) = await Start();
        var code = Code("evo");
        var id = await Design(admin, new { code, name = "演進", kind = "single", fields = new object[] { F("a", "甲", "string", new { required = true }) } });
        await admin.PostAsJsonAsync($"/dyn/data/{code}", new { a = "舊資料" });

        // 新增欄位後重新發布
        await Design(admin, new { code, name = "演進", kind = "single", fields = new object[] { F("a", "甲", "string", new { required = true }), F("b", "乙", "int") } });
        var row = (await J(await admin.GetAsync($"/dyn/data/{code}/list"))).GetProperty("rows")[0];
        Assert.Equal("舊資料", row.GetProperty("a").GetString());
        Assert.Equal(200, (await J(await admin.PostAsJsonAsync($"/dyn/data/{code}", new { a = "新資料", b = 7 }))).GetProperty("code").GetInt32());

        // 改型別：存草稿可以，發布被擋
        var chg = await J(await admin.PostAsJsonAsync("/dyn/form", new { code, name = "演進", kind = "single", fields = new object[] { F("a", "甲", "int") } }));
        var msg = await Err(await admin.PostAsync($"/dyn/form/{chg.GetProperty("data").GetProperty("formId").GetInt64()}/publish", null));
        Assert.Contains("不能更改型別", msg);

        // 刪除設計：預設保留資料表
        Assert.Equal(200, (await J(await admin.DeleteAsync($"/dyn/form/{id}"))).GetProperty("code").GetInt32());
    }

    // ================================================================ 樹表
    [Fact]
    public async Task Tree_forms_keep_parent_links_and_block_cycles_and_orphans()
    {
        var (_, admin) = await Start();
        var code = Code("tree");
        await Design(admin, new { code, name = "分類", kind = "tree", titleField = "name", fields = new object[] { F("name", "名稱", "string", new { required = true }) } });
        async Task<long> Add(string name, long parent) => (await J(await admin.PostAsJsonAsync($"/dyn/data/{code}", new { name, parentId = parent }))).GetProperty("data").GetProperty("id").GetInt64();
        var root = await Add("根", 0); var child = await Add("子", root); var leaf = await Add("孫", child);

        var rows = (await J(await admin.GetAsync($"/dyn/data/{code}/list"))).GetProperty("rows").EnumerateArray().ToList();
        Assert.Equal(3, rows.Count);                                                                      // 樹表不分頁，一次全給
        Assert.Equal(child, rows.Single(r => r.GetProperty("id").GetInt64() == leaf).GetProperty("parent_id").GetInt64());

        Assert.Contains("自己", await Err(await admin.PutAsJsonAsync($"/dyn/data/{code}/{root}", new { name = "根", parentId = leaf })));   // 掛到自己的下層
        Assert.Contains("自己", await Err(await admin.PutAsJsonAsync($"/dyn/data/{code}/{root}", new { name = "根", parentId = root })));
        Assert.Contains("下層", await Err(await admin.DeleteAsync($"/dyn/data/{code}/{root}")));          // 有下層不能刪
        Assert.Contains("不存在", await Err(await admin.PostAsJsonAsync($"/dyn/data/{code}", new { name = "孤兒", parentId = 99999 })));
        Assert.Equal(200, (await J(await admin.DeleteAsync($"/dyn/data/{code}/{leaf}"))).GetProperty("code").GetInt32());
    }

    // ================================================================ 主子表
    [Fact]
    public async Task Master_detail_saves_together_replaces_lines_and_cascades_delete()
    {
        var (_, admin) = await Start();
        var master = Code("mst"); var detail = Code("dtl");
        await Design(admin, new { code = master, name = "訂單主檔", kind = "master", fields = new object[] { F("no", "單號", "string", new { required = true }) } });
        Assert.Contains("找不到主表", await Err(await admin.PostAsync($"/dyn/form/{await Design(admin, new { code = Code("bad"), name = "壞明細", kind = "detail", parentCode = "nope", fields = new object[] { F("x", "x") } }, publish: false)}/publish", null)));
        await Design(admin, new { code = detail, name = "訂單明細", kind = "detail", parentCode = master, fields = new object[] { F("item", "品名", "string", new { required = true }), F("qty", "數量", "int") } });

        var add = await J(await admin.PostAsJsonAsync($"/dyn/data/{master}", new { no = "S1", details = new Dictionary<string, object> { [detail] = new[] { new { item = "螺絲", qty = 10 }, new { item = "螺帽", qty = 20 } } } }));
        var id = add.GetProperty("data").GetProperty("id").GetInt64();
        var got = (await J(await admin.GetAsync($"/dyn/data/{master}/{id}"))).GetProperty("data");
        Assert.Equal(2, got.GetProperty("details").GetProperty(detail).GetArrayLength());

        // 明細有錯：整筆回復（主表也不能留下）
        Assert.Contains("必填", await Err(await admin.PostAsJsonAsync($"/dyn/data/{master}", new { no = "S2", details = new Dictionary<string, object> { [detail] = new[] { new { qty = 1 } } } })));
        Assert.Equal(1, (await J(await admin.GetAsync($"/dyn/data/{master}/list"))).GetProperty("total").GetInt32());

        // 修改：明細整批取代；沒帶 details 就不動
        await admin.PutAsJsonAsync($"/dyn/data/{master}/{id}", new { no = "S1", details = new Dictionary<string, object> { [detail] = new[] { new { item = "墊片", qty = 3 } } } });
        var after = (await J(await admin.GetAsync($"/dyn/data/{master}/{id}"))).GetProperty("data").GetProperty("details").GetProperty(detail);
        Assert.Equal(1, after.GetArrayLength()); Assert.Equal("墊片", after[0].GetProperty("item").GetString());
        await admin.PutAsJsonAsync($"/dyn/data/{master}/{id}", new { no = "S1b" });
        Assert.Equal(1, (await J(await admin.GetAsync($"/dyn/data/{master}/{id}"))).GetProperty("data").GetProperty("details").GetProperty(detail).GetArrayLength());

        var meta = (await J(await admin.GetAsync($"/dyn/data/{master}/meta"))).GetProperty("data");
        Assert.Equal(detail, meta.GetProperty("details")[0].GetProperty("code").GetString());

        Assert.Contains("明細", await Err(await admin.PostAsJsonAsync($"/dyn/data/{detail}", new { item = "直接新增" })));  // 明細不能單獨新增
        Assert.Contains("還有明細表", await Err(await admin.DeleteAsync($"/dyn/form/{await FormId(admin, master)}")));
        await admin.DeleteAsync($"/dyn/data/{master}/{id}");
        using var scope = _f.Services.CreateScope();
        var store = scope.ServiceProvider.GetRequiredService<DynamicStore>();
        Assert.False((await store.ColumnNamesAsync($"dx_{detail}")).Count == 0);
    }

    private static async Task<long> FormId(HttpClient admin, string code)
    {
        var rows = (await J(await admin.GetAsync($"/dyn/form/list?pageSize=200&name={code}"))).GetProperty("rows");
        return rows.EnumerateArray().First(r => r.GetProperty("code").GetString() == code).GetProperty("formId").GetInt64();
    }

    // ================================================================ 簡單規則
    [Fact]
    public async Task Rules_set_fields_reject_saves_and_send_notifications()
    {
        var (app, admin) = await Start();
        var code = Code("rule");
        await Design(admin, new
        {
            code, name = "規則", kind = "single",
            fields = new object[] { F("amount", "金額", "decimal", new { required = true }), F("level", "等級", "string", new { readOnly = true }), F("owner", "負責人", "int") },
            rules = new object[]
            {
                new { on = "beforeSave", name = "大額標記", action = "setField", field = "level", value = "大額", conditions = new[] { new { field = "amount", op = "ge", value = "10000" } } },
                new { on = "beforeSave", name = "擋負數", action = "reject", message = "金額 {{amount}} 不能是負數", conditions = new[] { new { field = "amount", op = "lt", value = "0" } } },
                new { on = "afterSave", name = "通知負責人", action = "notify", userField = "owner", title = "新資料：{{amount}}", content = "金額 {{amount}}", conditions = new[] { new { field = "owner", op = "notEmpty", value = "" } } }
            }
        });
        using (var s0 = app.Services.CreateScope())
        {
            var nd = s0.ServiceProvider.GetRequiredService<MarkKe.Notify.NotifyDbContext>();
            var ch = await nd.Channels.FirstOrDefaultAsync(c => c.ChannelType == "inapp");
            if (ch is null) nd.Channels.Add(new MarkKe.Notify.NotifyChannel { ChannelType = "inapp", Enabled = true }); else ch.Enabled = true;
            await nd.SaveChangesAsync();
        }
        async Task<JsonElement> Get(long id) => (await J(await admin.GetAsync($"/dyn/data/{code}/{id}"))).GetProperty("data");
        var big = (await J(await admin.PostAsJsonAsync($"/dyn/data/{code}", new { amount = 20000, owner = 1 }))).GetProperty("data").GetProperty("id").GetInt64();
        Assert.Equal("大額", (await Get(big)).GetProperty("level").GetString());
        var small = (await J(await admin.PostAsJsonAsync($"/dyn/data/{code}", new { amount = 5 }))).GetProperty("data").GetProperty("id").GetInt64();
        Assert.True(!(await Get(small)).TryGetProperty("level", out var lv) || lv.ValueKind == JsonValueKind.Null);
        Assert.Equal("金額 -3 不能是負數", await Err(await admin.PostAsJsonAsync($"/dyn/data/{code}", new { amount = -3 })));

        // 通知
        using var scope = app.Services.CreateScope();
        var notify = scope.ServiceProvider.GetRequiredService<MarkKe.Notify.NotifyDbContext>();
        Assert.True(await notify.Inbox.AnyAsync(m => m.UserId == 1 && m.Title == "新資料：20000"));
    }

    // ================================================================ 程式鉤子與自訂按鈕
    private sealed class TestHook : DynamicHookBase
    {
        public static readonly List<string> Log = new();
        public override string FormCode => "hooked";
        public override IReadOnlyList<DynamicAction> Actions => [new("ping", "測試動作", "確定？")];
        public override Task BeforeSaveAsync(DynamicContext ctx, CancellationToken ct)
        {
            if (ctx.Row.TryGetValue("name", out var n) && n as string == "禁止") throw new ServiceException("名稱不能是禁止");
            if (ctx.IsNew) ctx.Row["code2"] = "AUTO-" + ctx.Row["name"];
            Log.Add("before:" + (ctx.IsNew ? "new" : "edit"));
            return Task.CompletedTask;
        }
        public override Task AfterSaveAsync(DynamicContext ctx, CancellationToken ct) { Log.Add("after:" + ctx.Id); return Task.CompletedTask; }
        public override Task BeforeDeleteAsync(DynamicContext ctx, CancellationToken ct) { if (ctx.Row["name"] as string == "保留") throw new ServiceException("不能刪除保留"); return Task.CompletedTask; }
        public override Task<object?> ExecuteActionAsync(string key, DynamicContext ctx, CancellationToken ct) => Task.FromResult<object?>("pong:" + ctx.Row["name"]);
    }

    [Fact]
    public async Task Code_hooks_can_change_block_and_add_actions()
    {
        var (_, admin) = await Start(s => s.AddSingleton<IDynamicHook, TestHook>());
        // 這個表單代碼固定（鉤子用代碼對應）；同一個資料庫只設計一次
        var existing = await J(await admin.GetAsync("/dyn/form/list?name=hooked"));
        if (!existing.GetProperty("rows").EnumerateArray().Any(r => r.GetProperty("code").GetString() == "hooked"))
            await Design(admin, new { code = "hooked", name = "鉤子", kind = "single", fields = new object[] { F("name", "名稱", "string", new { required = true }), F("code2", "自動編號", "string", new { readOnly = true }) } });

        var id = (await J(await admin.PostAsJsonAsync("/dyn/data/hooked", new { name = "甲" }))).GetProperty("data").GetProperty("id").GetInt64();
        Assert.Equal("AUTO-甲", (await J(await admin.GetAsync($"/dyn/data/hooked/{id}"))).GetProperty("data").GetProperty("code2").GetString());
        Assert.Contains("after:" + id, TestHook.Log);
        Assert.Equal("名稱不能是禁止", await Err(await admin.PostAsJsonAsync("/dyn/data/hooked", new { name = "禁止" })));

        var keep = (await J(await admin.PostAsJsonAsync("/dyn/data/hooked", new { name = "保留" }))).GetProperty("data").GetProperty("id").GetInt64();
        Assert.Equal("不能刪除保留", await Err(await admin.DeleteAsync($"/dyn/data/hooked/{keep}")));

        var meta = (await J(await admin.GetAsync("/dyn/data/hooked/meta"))).GetProperty("data");
        Assert.Equal("ping", meta.GetProperty("actions")[0].GetProperty("key").GetString());
        Assert.Equal("pong:甲", (await J(await admin.PostAsync($"/dyn/data/hooked/{id}/action/ping", null))).GetProperty("data").GetString());
        Assert.Contains("找不到", await Err(await admin.PostAsync($"/dyn/data/hooked/{id}/action/nope", null)));
    }

    // ================================================================ 綁定簽核流程
    [Fact]
    public async Task Bound_workflow_submits_rows_locks_them_and_writes_the_result_back()
    {
        var (app, admin) = await Start();
        long approver;
        using (var scope = app.Services.CreateScope())
        {
            var core = scope.ServiceProvider.GetRequiredService<MarkKeDbContext>();
            var u = new MarkKe.Data.Entities.SysUser { UserName = Code("dynappr"), NickName = "簽核人", DeptId = 103, Status = "0", DelFlag = "0", Password = "x", UserType = "00" };
            core.SysUsers.Add(u); await core.SaveChangesAsync(); approver = u.UserId;
        }
        var flow = Code("dynflow");
        var graph = new { nodes = new object[] { new { id = "s", type = "start" }, new { id = "a", type = "approval", name = "主管", mode = "all", approvers = new[] { new { type = "user", userId = approver } } }, new { id = "e", type = "end" } },
                          edges = new object[] { new { from = "s", to = "a" }, new { from = "a", to = "e" } } };
        var did = (await J(await admin.PostAsJsonAsync("/wf/definition", new { code = flow, name = "表單簽核", graph }))).GetProperty("data").GetProperty("definitionId").GetInt64();
        await admin.PostAsync($"/wf/definition/{did}/publish", null);

        var code = Code("leave");
        await Design(admin, new
        {
            code, name = "請假單", kind = "single", titleField = "who", workflowCode = flow,
            fields = new object[] { F("who", "姓名", "string", new { required = true }), F("days", "天數", "int"), F("result", "結果", "string", new { readOnly = true }) },
            rules = new object[] { new { on = "afterApproved", name = "標記通過", action = "setField", field = "result", value = "{{who}} 的假已核准" } }
        });
        async Task<JsonElement> Row(long id) => (await J(await admin.GetAsync($"/dyn/data/{code}/{id}"))).GetProperty("data");
        async Task<long> Add(string who) => (await J(await admin.PostAsJsonAsync($"/dyn/data/{code}", new { who, days = 3 }))).GetProperty("data").GetProperty("id").GetInt64();

        var a = await Add("小明");
        var sub = await J(await admin.PostAsync($"/dyn/data/{code}/{a}/submit", null));
        Assert.Equal(200, sub.GetProperty("code").GetInt32());
        var instId = sub.GetProperty("data").GetProperty("instanceId").GetInt64();
        Assert.Equal("running", (await Row(a)).GetProperty("wf_status").GetString());
        Assert.Equal(instId, (await Row(a)).GetProperty("wf_instance_id").GetInt64());

        // 簽核中：不能改、不能刪、不能重複送
        Assert.Contains("簽核中", await Err(await admin.PutAsJsonAsync($"/dyn/data/{code}/{a}", new { who = "改名" })));
        Assert.Contains("簽核中", await Err(await admin.DeleteAsync($"/dyn/data/{code}/{a}")));
        Assert.Contains("簽核中", await Err(await admin.PostAsync($"/dyn/data/{code}/{a}/submit", null)));

        // 簽核單的表單資料帶著欄位值，業務編號指回這筆資料
        using (var scope = app.Services.CreateScope())
        {
            var wfdb = scope.ServiceProvider.GetRequiredService<MarkKe.Workflow.WorkflowDbContext>();
            var inst = await wfdb.Instances.AsNoTracking().FirstAsync(i => i.InstanceId == instId);
            Assert.Equal($"dyn:{code}:{a}", inst.BusinessKey);
            Assert.Contains("\"days\":3", inst.DataJson);
            Assert.Equal("請假單：小明", inst.Title);

            var wf = scope.ServiceProvider.GetRequiredService<MarkKe.Workflow.IWorkflowService>();
            var task = await wfdb.Tasks.AsNoTracking().FirstAsync(x => x.InstanceId == instId && x.Status == "pending");
            await wf.ActAsync(task.TaskId, approver, new MarkKe.Workflow.TaskActionRequest { Action = "approve" });
        }
        var done = await Row(a);
        Assert.Equal("approved", done.GetProperty("wf_status").GetString());
        Assert.Equal("小明 的假已核准", done.GetProperty("result").GetString());               // 核准後規則把欄位寫回
        Assert.Contains("簽核中或已核准", await Err(await admin.PutAsJsonAsync($"/dyn/data/{code}/{a}", new { who = "改名" })));

        // 否決與撤回後可以修改並重新送出
        var b = await Add("小華");
        var instB = (await J(await admin.PostAsync($"/dyn/data/{code}/{b}/submit", null))).GetProperty("data").GetProperty("instanceId").GetInt64();
        using (var scope = app.Services.CreateScope())
        {
            var wf = scope.ServiceProvider.GetRequiredService<MarkKe.Workflow.IWorkflowService>();
            await wf.WithdrawAsync(instB, 1, "不請了");
        }
        Assert.Equal("withdrawn", (await Row(b)).GetProperty("wf_status").GetString());
        Assert.Equal(200, (await J(await admin.PutAsJsonAsync($"/dyn/data/{code}/{b}", new { who = "小華", days = 5 }))).GetProperty("code").GetInt32());
        Assert.Equal(200, (await J(await admin.PostAsync($"/dyn/data/{code}/{b}/submit", null))).GetProperty("code").GetInt32());
        Assert.Equal("running", (await Row(b)).GetProperty("wf_status").GetString());

        // 沒綁定流程的表單不能送簽
        var plain = Code("plain");
        await Design(admin, new { code = plain, name = "一般", kind = "single", fields = new object[] { F("a", "甲") } });
        var pid = (await J(await admin.PostAsJsonAsync($"/dyn/data/{plain}", new { a = "x" }))).GetProperty("data").GetProperty("id").GetInt64();
        Assert.Contains("沒有綁定", await Err(await admin.PostAsync($"/dyn/data/{plain}/{pid}/submit", null)));
    }

    // ================================================================ Excel 匯出入
    [Fact]
    public async Task Excel_export_template_and_import_round_trip()
    {
        var (_, admin) = await Start();
        var code = Code("xls");
        await Design(admin, new
        {
            code, name = "Excel", kind = "single", titleField = "sku",
            fields = new object[]
            {
                F("sku", "料號", "string", new { required = true, unique = true, inSearch = true, searchMode = "like" }),
                F("qty", "數量", "int"), F("due", "到期日", "date"), F("vip", "VIP", "bool"),
                F("grade", "等級", "select", new { options = new[] { new { value = "A", label = "甲級" }, new { value = "B", label = "乙級" } } })
            }
        });
        async Task<long> Add(object row) => (await J(await admin.PostAsJsonAsync($"/dyn/data/{code}", row))).GetProperty("data").GetProperty("id").GetInt64();
        await Add(new { sku = "P-1", qty = 5, due = "2026-05-01", vip = true, grade = "A" });
        await Add(new { sku = "P-2", qty = 7, due = "2026-06-02", vip = false, grade = "B" });

        // 匯出：標題用顯示名稱，下拉顯示名稱，布林顯示是／否
        var exp = await admin.PostAsync($"/dyn/data/{code}/export", new FormUrlEncodedContent(new Dictionary<string, string> { ["sku"] = "P-1" }));
        Assert.Equal("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", exp.Content.Headers.ContentType!.MediaType);
        var rows = MiniExcelLibs.MiniExcel.Query(await exp.Content.ReadAsStreamAsync(), useHeaderRow: true).Cast<IDictionary<string, object?>>().ToList();
        Assert.Single(rows);
        Assert.Equal("P-1", rows[0]["料號"]); Assert.Equal("甲級", rows[0]["等級"]); Assert.Equal("是", rows[0]["VIP"]);

        // 範本：只有標題
        var tpl = await admin.PostAsync($"/dyn/data/{code}/importTemplate", null);
        var th = MiniExcelLibs.MiniExcel.Query(await tpl.Content.ReadAsStreamAsync(), useHeaderRow: true).Cast<IDictionary<string, object?>>().First().Keys;
        Assert.Contains("料號", th); Assert.Contains("等級", th);

        // 匯入：新增、依唯一欄位更新、錯誤列回報
        var ms = new MemoryStream();
        await MiniExcelLibs.MiniExcel.SaveAsAsync(ms, new[]
        {
            new Dictionary<string, object?> { ["料號"] = "P-3", ["數量"] = 9, ["到期日"] = new DateTime(2026, 7, 3), ["VIP"] = "是", ["等級"] = "乙級" },
            new Dictionary<string, object?> { ["料號"] = "P-1", ["數量"] = 50, ["到期日"] = "2026-05-01", ["VIP"] = "否", ["等級"] = "甲級" },
            new Dictionary<string, object?> { ["料號"] = null, ["數量"] = 1, ["到期日"] = null, ["VIP"] = null, ["等級"] = null },
            new Dictionary<string, object?> { ["料號"] = "P-4", ["數量"] = "abc", ["到期日"] = null, ["VIP"] = null, ["等級"] = null },
        });
        ms.Position = 0;
        async Task<JsonElement> Upload(int update)
        {
            var form = new MultipartFormDataContent { { new StreamContent(new MemoryStream(ms.ToArray())), "file", "a.xlsx" } };
            return await J(await admin.PostAsync($"/dyn/data/{code}/importData?updateSupport={update}", form));
        }
        var res = await Upload(1);
        var msg = res.GetProperty("msg").GetString()!;
        Assert.Contains("新增 1 筆，更新 1 筆，失敗 2 筆", msg);
        Assert.Contains("第 4 列：「料號」", msg);
        Assert.Contains("第 5 列", msg);
        var list = (await J(await admin.GetAsync($"/dyn/data/{code}/list?sku=P-"))).GetProperty("rows").EnumerateArray().ToList();
        Assert.Equal(3, list.Count);
        var p1 = list.Single(r => r.GetProperty("sku").GetString() == "P-1");
        Assert.Equal(50, p1.GetProperty("qty").GetInt64()); Assert.False(p1.GetProperty("vip").GetBoolean());
        var p3 = list.Single(r => r.GetProperty("sku").GetString() == "P-3");
        Assert.Equal("2026-07-03", p3.GetProperty("due").GetString()); Assert.Equal("B", p3.GetProperty("grade").GetString()); Assert.True(p3.GetProperty("vip").GetBoolean());

        // 不勾更新：已存在的料號被唯一檢查擋下並回報
        var again = (await Upload(0)).GetProperty("msg").GetString()!;
        Assert.Contains("相同的資料", again);

        // 不是 Excel
        var bad = await admin.PostAsync($"/dyn/data/{code}/importData", new MultipartFormDataContent { { new ByteArrayContent("hi"u8.ToArray()), "file", "a.xlsx" } });
        Assert.Equal(500, (await J(bad)).GetProperty("code").GetInt32());
    }

    // ================================================================ 關聯欄位
    [Fact]
    public async Task Reference_fields_check_existence_show_labels_and_import_by_text()
    {
        var (app, admin) = await Start();
        var dictType = Code("dyn_dict_");
        using (var scope = app.Services.CreateScope())
        {
            var core = scope.ServiceProvider.GetRequiredService<MarkKeDbContext>();
            core.SysDictData.Add(new MarkKe.Data.Entities.SysDictData { DictType = dictType, DictLabel = "高", DictValue = "h", DictSort = 1, Status = "0" });
            core.SysDictData.Add(new MarkKe.Data.Entities.SysDictData { DictType = dictType, DictLabel = "低", DictValue = "l", DictSort = 2, Status = "0" });
            await core.SaveChangesAsync();
        }
        var code = Code("ref");
        var bad = await J(await admin.PostAsJsonAsync("/dyn/form/validate", new { code, name = "x", kind = "single", fields = new object[] { F("lv", "等級", "dict") } }));
        Assert.Contains(bad.GetProperty("data").EnumerateArray(), e => e.GetString()!.Contains("字典類型"));

        await Design(admin, new
        {
            code, name = "關聯", kind = "single", titleField = "title",
            fields = new object[] { F("title", "標題", "string", new { required = true }), F("lv", "等級", "dict", new { dictType }), F("owner", "負責人", "user"), F("dept", "部門", "dept") }
        });
        var opts = (await J(await admin.GetAsync($"/dyn/ref/dict/{dictType}"))).GetProperty("data");
        Assert.Equal(["h", "l"], opts.EnumerateArray().Select(o => o.GetProperty("value").GetString()!).ToArray());
        Assert.Contains(((await J(await admin.GetAsync("/dyn/ref/user?keyword=admin"))).GetProperty("data")).EnumerateArray(), u => u.GetProperty("account").GetString() == "admin");
        Assert.True((await J(await admin.GetAsync("/dyn/ref/dept"))).GetProperty("data").GetArrayLength() > 0);

        var deptId = (await J(await admin.GetAsync("/dyn/ref/dept"))).GetProperty("data")[0].GetProperty("id").GetInt64();
        var ok = await J(await admin.PostAsJsonAsync($"/dyn/data/{code}", new { title = "一", lv = "h", owner = 1, dept = deptId }));
        Assert.Equal(200, ok.GetProperty("code").GetInt32());
        var id = ok.GetProperty("data").GetProperty("id").GetInt64();
        var row = (await J(await admin.GetAsync($"/dyn/data/{code}/{id}"))).GetProperty("data");
        Assert.Equal("h", row.GetProperty("lv").GetString()); Assert.Equal("高", row.GetProperty("lv__label").GetString());
        Assert.Equal(1, row.GetProperty("owner").GetInt64()); Assert.False(string.IsNullOrEmpty(row.GetProperty("owner__label").GetString()));
        Assert.False(string.IsNullOrEmpty(row.GetProperty("dept__label").GetString()));
        Assert.Equal("高", (await J(await admin.GetAsync($"/dyn/data/{code}/list"))).GetProperty("rows")[0].GetProperty("lv__label").GetString());

        Assert.Contains("字典值不存在", await Err(await admin.PostAsJsonAsync($"/dyn/data/{code}", new { title = "二", lv = "zzz" })));
        Assert.Contains("使用者不存在", await Err(await admin.PostAsJsonAsync($"/dyn/data/{code}", new { title = "三", owner = 987654 })));
        Assert.Contains("部門不存在", await Err(await admin.PostAsJsonAsync($"/dyn/data/{code}", new { title = "四", dept = 987654 })));

        // Excel：匯入用文字（標籤、帳號），匯出也是文字
        var ms = new MemoryStream();
        await MiniExcelLibs.MiniExcel.SaveAsAsync(ms, new[]
        {
            new Dictionary<string, object?> { ["標題"] = "匯入一", ["等級"] = "低", ["負責人"] = "admin", ["部門"] = null },
            new Dictionary<string, object?> { ["標題"] = "匯入二", ["等級"] = "不存在", ["負責人"] = null, ["部門"] = null },
        });
        var form = new MultipartFormDataContent { { new ByteArrayContent(ms.ToArray()), "file", "a.xlsx" } };
        var msg = (await J(await admin.PostAsync($"/dyn/data/{code}/importData", form))).GetProperty("msg").GetString()!;
        Assert.Contains("新增 1 筆", msg); Assert.Contains("找不到「不存在」", msg);
        var exp = await admin.PostAsync($"/dyn/data/{code}/export", new FormUrlEncodedContent(new Dictionary<string, string>()));
        var rows = MiniExcelLibs.MiniExcel.Query(await exp.Content.ReadAsStreamAsync(), useHeaderRow: true).Cast<IDictionary<string, object?>>().ToList();
        Assert.Contains(rows, r => (string?)r["標題"] == "匯入一" && (string?)r["等級"] == "低");
    }

    // ================================================================ 關卡欄位權限與修改紀錄
    [Fact]
    public async Task Stage_field_permissions_hide_lock_require_and_log_changes()
    {
        var (app, admin) = await Start();
        var flow = Code("permflow"); var master = Code("po"); var detail = Code("poi");
        var graph = new
        {
            nodes = new object[]
            {
                new { id = "s", type = "start" },
                new { id = "a", type = "approval", name = "採購", mode = "all", selfRule = "allow", approvers = new[] { new { type = "user", userId = 1 } },
                      fieldPerms = new object[] { new { form = master, field = "amount", mode = "required" }, new { form = master, field = "note", mode = "edit" }, new { form = master, field = "secret", mode = "hidden" }, new { form = master, field = detail + ".qty", mode = "edit" }, new { form = master, field = detail + ".item", mode = "readonly" } },
                      detailPerms = new object[] { new { form = master, detail, canAdd = true, canDelete = false } } },
                new { id = "e", type = "end" }
            },
            edges = new object[] { new { from = "s", to = "a" }, new { from = "a", to = "e" } }
        };
        var did = (await J(await admin.PostAsJsonAsync("/wf/definition", new { code = flow, name = "權限流程", graph }))).GetProperty("data").GetProperty("definitionId").GetInt64();
        Assert.Equal(200, (await J(await admin.PostAsync($"/wf/definition/{did}/publish", null))).GetProperty("code").GetInt32());

        await Design(admin, new { code = master, name = "請購單", kind = "master", titleField = "title", workflowCode = flow,
            fields = new object[] { F("title", "標題", "string", new { required = true }), F("amount", "金額", "int"), F("note", "批註", "string"), F("secret", "機密", "string") } });
        await Design(admin, new { code = detail, name = "請購明細", kind = "detail", parentCode = master, fields = new object[] { F("item", "品名", "string"), F("qty", "數量", "int") } });

        var forms = (await J(await admin.GetAsync($"/dyn/task/forms/{flow}"))).GetProperty("data");
        Assert.Equal(master, forms[0].GetProperty("code").GetString());
        Assert.Equal(detail, forms[0].GetProperty("details")[0].GetProperty("code").GetString());

        var id = (await J(await admin.PostAsJsonAsync($"/dyn/data/{master}", new { title = "T", secret = "S", details = new Dictionary<string, object> { [detail] = new[] { new { item = "螺絲", qty = 1 }, new { item = "螺帽", qty = 2 } } } }))).GetProperty("data").GetProperty("id").GetInt64();
        var inst = (await J(await admin.PostAsync($"/dyn/data/{master}/{id}/submit", null))).GetProperty("data").GetProperty("instanceId").GetInt64();

        // 簽核人看到的表單：機密欄位拿掉，權限標示正確
        var view = (await J(await admin.GetAsync($"/dyn/task/instance/{inst}"))).GetProperty("data");
        Assert.True(view.GetProperty("editable").GetBoolean());
        var taskId = view.GetProperty("taskId").GetInt64();
        Assert.Equal("required", view.GetProperty("perms").GetProperty("amount").GetString());
        Assert.Equal("readonly", view.GetProperty("perms").GetProperty("title").GetString());
        Assert.Equal("hidden", view.GetProperty("perms").GetProperty("secret").GetString());
        Assert.False(view.GetProperty("row").TryGetProperty("secret", out _));
        // 簽核單明細的表單資料也看不到機密欄位
        var wfData = (await J(await admin.GetAsync($"/wf/instance/{inst}"))).GetProperty("data").GetProperty("data");
        Assert.False(wfData.TryGetProperty("secret", out _)); Assert.True(wfData.TryGetProperty("title", out _));

        // 必填沒填 → 不能同意
        Assert.Contains("請先填寫「金額」", await Err(await admin.PostAsJsonAsync($"/wf/task/{taskId}/act", new { action = "approve" })));

        // 修改：唯讀欄位被忽略、可改欄位生效；明細不能刪、可以新增、唯讀的品名不會被改
        var lines = view.GetProperty("row").GetProperty("details").GetProperty(detail).EnumerateArray().ToList();
        var l1 = lines[0].GetProperty("id").GetInt64(); var l2 = lines[1].GetProperty("id").GetInt64();
        Assert.Contains("不能刪除", await Err(await admin.PutAsJsonAsync($"/dyn/task/{taskId}", new { note = "x", details = new Dictionary<string, object> { [detail] = new[] { new { id = l1, qty = 5 } } } })));
        var save = await J(await admin.PutAsJsonAsync($"/dyn/task/{taskId}", new
        {
            title = "被竄改", amount = 99, note = "採購批註", secret = "改機密",
            details = new Dictionary<string, object> { [detail] = new object[] { new { id = l1, item = "竄改品名", qty = 5 }, new { id = l2, qty = 2 }, new { item = "新品", qty = 9 } } }
        }));
        Assert.True(save.GetProperty("code").GetInt32() == 200, save.ToString());
        var row = (await J(await admin.GetAsync($"/dyn/data/{master}/{id}"))).GetProperty("data");
        Assert.Equal("T", row.GetProperty("title").GetString());                  // 唯讀：不變
        Assert.Equal("S", row.GetProperty("secret").GetString());                 // 隱藏：不變
        Assert.Equal(99, row.GetProperty("amount").GetInt64()); Assert.Equal("採購批註", row.GetProperty("note").GetString());
        var dl = row.GetProperty("details").GetProperty(detail).EnumerateArray().ToList();
        Assert.Equal(3, dl.Count);
        Assert.Equal("螺絲", dl.Single(x => x.GetProperty("id").GetInt64() == l1).GetProperty("item").GetString());
        Assert.Equal(5, dl.Single(x => x.GetProperty("id").GetInt64() == l1).GetProperty("qty").GetInt64());

        // 簽核單的表單資料同步（條件分支才不會用舊值）
        using (var scope = app.Services.CreateScope())
            Assert.Contains("\"amount\":99", (await scope.ServiceProvider.GetRequiredService<MarkKe.Workflow.WorkflowDbContext>().Instances.AsNoTracking().FirstAsync(i => i.InstanceId == inst)).DataJson);

        // 修改紀錄
        var changes = (await J(await admin.GetAsync($"/dyn/data/{master}/{id}/changes"))).GetProperty("data").EnumerateArray().ToList();
        Assert.Contains(changes, c => c.GetProperty("field").GetString() == "note" && c.GetProperty("source").GetString() == "task" && c.GetProperty("nodeName").GetString() == "採購" && c.GetProperty("newValue").GetString() == "採購批註");
        Assert.Contains(changes, c => c.GetProperty("field").GetString() == "amount" && c.GetProperty("newValue").GetString() == "99");
        Assert.DoesNotContain(changes, c => c.GetProperty("field").GetString() is "title" or "secret");
        Assert.Contains(changes, c => c.GetProperty("field").GetString() == $"{detail}#{l1}.qty");
        Assert.Contains(changes, c => c.GetProperty("source").GetString() == "create");

        // 同意後資料鎖定，簽核人不能再改
        Assert.Equal(200, (await J(await admin.PostAsJsonAsync($"/wf/task/{taskId}/act", new { action = "approve" }))).GetProperty("code").GetInt32());
        Assert.Contains("已處理", await Err(await admin.PutAsJsonAsync($"/dyn/task/{taskId}", new { note = "後來" })));
        var after = (await J(await admin.GetAsync($"/dyn/task/instance/{inst}"))).GetProperty("data");
        Assert.False(after.GetProperty("editable").GetBoolean());
    }

    // ================================================================ 單號規則
    [Fact]
    public async Task Serial_numbers_follow_rules_scope_by_field_and_are_never_reused()
    {
        var (app, admin) = await Start();
        var code = Code("sn");
        var ym = DateTime.Now.ToString("yyyyMM");

        // 規則檢查
        var bad = await J(await admin.PostAsJsonAsync("/dyn/form/validate", new { code, name = "x", kind = "single", fields = new object[] {
            F("no", "單號", "serial", new { serial = new { pattern = "AB-{yyyyMM}", reset = "month" } }), F("no2", "單號2", "serial", new { serial = new { pattern = "{0000}{00}{zzz}", reset = "week" } }), F("no3", "單號3", "serial", new { serial = new { pattern = "{field:nope}-{000}" } }), F("a", "甲") } }));
        var errs = string.Join("|", bad.GetProperty("data").EnumerateArray().Select(e => e.GetString()));
        Assert.Contains("有且只有一個流水號", errs); Assert.Contains("看不懂的代號", errs); Assert.Contains("歸零時機", errs); Assert.Contains("不存在的欄位", errs);

        await Design(admin, new { code, name = "單號測試", kind = "single", titleField = "title", fields = new object[]
        {
            F("no", "單號", "serial", new { serial = new { pattern = "PO-{yyyyMM}-{field:dept}-{000}", reset = "month" } }),
            F("title", "標題", "string", new { required = true }), F("dept", "部門碼", "string", new { required = true })
        } });
        async Task<(long Id, string No)> Add(string dept)
        {
            var r = await J(await admin.PostAsJsonAsync($"/dyn/data/{code}", new { title = "t", dept, no = "我自己填的" }));      // 請求裡的單號會被忽略
            Assert.Equal(200, r.GetProperty("code").GetInt32());
            var id = r.GetProperty("data").GetProperty("id").GetInt64();
            return (id, (await J(await admin.GetAsync($"/dyn/data/{code}/{id}"))).GetProperty("data").GetProperty("no").GetString()!);
        }
        var a1 = await Add("A"); var a2 = await Add("A"); var b1 = await Add("B");
        Assert.Equal($"PO-{ym}-A-001", a1.No); Assert.Equal($"PO-{ym}-A-002", a2.No); Assert.Equal($"PO-{ym}-B-001", b1.No);   // 各部門各自計數

        // 修改不會換號；也改不了
        await admin.PutAsJsonAsync($"/dyn/data/{code}/{a1.Id}", new { title = "改", dept = "A", no = "X" });
        Assert.Equal($"PO-{ym}-A-001", (await J(await admin.GetAsync($"/dyn/data/{code}/{a1.Id}"))).GetProperty("data").GetProperty("no").GetString());

        // 刪掉最後一筆，號碼不重複使用
        await admin.DeleteAsync($"/dyn/data/{code}/{a2.Id}");
        Assert.Equal($"PO-{ym}-A-003", (await Add("A")).No);

        // 缺少規則引用的欄位值 → 儲存失敗，而且不會吃掉號碼
        Assert.Contains("部門碼", await Err(await admin.PostAsJsonAsync($"/dyn/data/{code}", new { title = "t" })));
        Assert.Equal($"PO-{ym}-A-004", (await Add("A")).No);

        // 同時儲存：號碼不重複
        var tasks = Enumerable.Range(0, 8).Select(_ => Add("C")).ToArray();
        var all = (await Task.WhenAll(tasks)).Select(x => x.No).ToList();
        Assert.Equal(8, all.Distinct().Count());
    }

    [Fact]
    public async Task Serial_number_becomes_the_workflow_document_number()
    {
        var (_, admin) = await Start();
        var flow = Code("snflow");
        var graph = new { nodes = new object[] { new { id = "s", type = "start" }, new { id = "a", type = "approval", name = "簽", selfRule = "allow", approvers = new[] { new { type = "user", userId = 1 } } }, new { id = "e", type = "end" } }, edges = new object[] { new { from = "s", to = "a" }, new { from = "a", to = "e" } } };
        var did = (await J(await admin.PostAsJsonAsync("/wf/definition", new { code = flow, name = "單號流程", graph }))).GetProperty("data").GetProperty("definitionId").GetInt64();
        await admin.PostAsync($"/wf/definition/{did}/publish", null);
        var code = Code("snw");
        await Design(admin, new { code, name = "請假單", kind = "single", workflowCode = flow, fields = new object[] { F("no", "單號", "serial", new { serial = new { pattern = "LV{yy}{MM}{0000}", reset = "year" } }), F("who", "姓名") } });
        var id = (await J(await admin.PostAsJsonAsync($"/dyn/data/{code}", new { who = "A" }))).GetProperty("data").GetProperty("id").GetInt64();
        var no = (await J(await admin.GetAsync($"/dyn/data/{code}/{id}"))).GetProperty("data").GetProperty("no").GetString()!;
        Assert.Matches(@"^LV\d{4}0001$", no);
        var inst = (await J(await admin.PostAsync($"/dyn/data/{code}/{id}/submit", null))).GetProperty("data").GetProperty("instanceId").GetInt64();
        var d = (await J(await admin.GetAsync($"/wf/instance/{inst}"))).GetProperty("data");
        Assert.Equal(no, d.GetProperty("docNo").GetString());
        Assert.Contains(no, d.GetProperty("title").GetString());
        Assert.Contains(no, (await J(await admin.GetAsync("/wf/todo"))).GetProperty("rows").EnumerateArray().First(r => r.GetProperty("instanceId").GetInt64() == inst).GetProperty("docNo").GetString());
    }

    // ================================================================ 共用檔案儲存與附件欄位
    [Fact]
    public async Task Attachments_are_stored_checked_bound_and_removed_with_the_data()
    {
        var (app, admin) = await Start();
        var root = Path.Combine(Path.GetTempPath(), "markke-att-" + Guid.NewGuid().ToString("N"));
        try
        {
            // 設定：驗證、遮蔽、儲存到自訂資料夾（網路路徑同樣用這個欄位）、實測
            Assert.Contains("FTP 主機", await Err(await admin.PutAsJsonAsync("/storage/config", new { provider = "ftp" })));
            Assert.Contains("R2", await Err(await admin.PutAsJsonAsync("/storage/config", new { provider = "r2" })));
            Assert.Equal(200, (await J(await admin.PutAsJsonAsync("/storage/config", new { provider = "local", localDir = root, maxSizeMb = 1 }))).GetProperty("code").GetInt32());
            Assert.Equal(root, (await J(await admin.GetAsync("/storage/config"))).GetProperty("data").GetProperty("localDir").GetString());
            Assert.Equal(200, (await J(await admin.PostAsJsonAsync("/storage/test", new { provider = "local", localDir = root }))).GetProperty("code").GetInt32());

            var code = Code("att");
            await Design(admin, new { code, name = "附件單", kind = "single", fields = new object[] { F("title", "標題"), F("doc", "文件", "file", new { accept = ".pdf,.txt", maxFiles = 2 }) } });
            async Task<(long Id, string Name)> Up(string name, byte[] data, string scope = null!)
            {
                var form = new MultipartFormDataContent { { new ByteArrayContent(data), "file", name } };
                var r = await J(await admin.PostAsync($"/storage/upload?scope={Uri.EscapeDataString(scope ?? "dyn:" + code)}", form));
                Assert.True(r.GetProperty("code").GetInt32() == 200, r.ToString());
                return (r.GetProperty("data").GetProperty("fileId").GetInt64(), name);
            }

            // 上傳檢查
            Assert.Contains("不允許", await Err(await admin.PostAsync($"/storage/upload?scope=dyn:{code}", new MultipartFormDataContent { { new ByteArrayContent([1, 2, 3]), "file", "run.exe" } })));
            Assert.Contains("上限", await Err(await admin.PostAsync($"/storage/upload?scope=dyn:{code}", new MultipartFormDataContent { { new ByteArrayContent(new byte[2 * 1024 * 1024]), "file", "big.pdf" } })));
            Assert.Contains("不支援", await Err(await admin.PostAsync("/storage/upload?scope=xxx:1", new MultipartFormDataContent { { new ByteArrayContent([1]), "file", "a.pdf" } })));

            var f1 = await Up("合約.pdf", "pdf-content"u8.ToArray());
            var f2 = await Up("備註.txt", "note"u8.ToArray());
            var f3 = await Up("三.txt", "three"u8.ToArray());
            var png = await Up("圖.png", [1, 2, 3]);

            // 下載（暫存檔：上傳者本人）
            var dl = await admin.GetAsync($"/storage/file/{f1.Id}");
            Assert.Equal("pdf-content", await dl.Content.ReadAsStringAsync());
            Assert.Contains("filename", dl.Content.Headers.ContentDisposition!.ToString());
            Assert.True(Directory.GetFiles(root, "*", SearchOption.AllDirectories).Length >= 4);          // 真的寫進自訂資料夾

            // 綁定時的檢查
            Assert.Contains("最多 2", await Err(await admin.PostAsJsonAsync($"/dyn/data/{code}", new { title = "x", doc = $"{f1.Id},{f2.Id},{f3.Id}" })));
            Assert.Contains("只接受", await Err(await admin.PostAsJsonAsync($"/dyn/data/{code}", new { title = "x", doc = png.Id.ToString() })));
            Assert.Contains("不存在", await Err(await admin.PostAsJsonAsync($"/dyn/data/{code}", new { title = "x", doc = "999999" })));
            Assert.Contains("不正確", await Err(await admin.PostAsJsonAsync($"/dyn/data/{code}", new { title = "x", doc = "abc" })));

            var id = (await J(await admin.PostAsJsonAsync($"/dyn/data/{code}", new { title = "A", doc = $"{f1.Id},{f2.Id}" }))).GetProperty("data").GetProperty("id").GetInt64();
            var row = (await J(await admin.GetAsync($"/dyn/data/{code}/{id}"))).GetProperty("data");
            Assert.Equal(["合約.pdf", "備註.txt"], row.GetProperty("doc__files").EnumerateArray().Select(x => x.GetProperty("name").GetString()!).ToArray());
            Assert.Equal(200, (await admin.GetAsync($"/storage/file/{f1.Id}")).Content.Headers.ContentLength > 0 ? 200 : 0);

            // 已被這筆資料使用的檔案，另一筆不能用
            Assert.Contains("已被其他資料使用", await Err(await admin.PostAsJsonAsync($"/dyn/data/{code}", new { title = "B", doc = f1.Id.ToString() })));

            // 換檔：舊檔被刪除、新檔綁定
            var f4 = await Up("新.txt", "new"u8.ToArray());
            Assert.Equal(200, (await J(await admin.PutAsJsonAsync($"/dyn/data/{code}/{id}", new { title = "A", doc = $"{f1.Id},{f4.Id}" }))).GetProperty("code").GetInt32());
            Assert.Contains("不存在", await Err(await admin.GetAsync($"/storage/file/{f2.Id}")));
            Assert.Equal("new", await (await admin.GetAsync($"/storage/file/{f4.Id}")).Content.ReadAsStringAsync());

            // 沒有權限的人：看不到這張單的檔案、也不能上傳
            using (var scope = app.Services.CreateScope())
            {
                var policy = scope.ServiceProvider.GetServices<MarkKe.Storage.IFileAccessPolicy>().Single(x => x.ScopePrefix == "dyn:");
                var nobody = new MarkKe.Framework.Security.LoginUser { UserId = 424242 };
                var obj = await scope.ServiceProvider.GetRequiredService<MarkKe.Storage.StorageService>().FindAsync(f1.Id);
                Assert.False(await policy.CanReadAsync(obj!, nobody, default));
                Assert.False(await policy.CanUploadAsync("dyn:" + code, nobody, default));
                nobody.Permissions.Add($"dyn:{code}:list"); nobody.Permissions.Add($"dyn:{code}:add");
                Assert.True(await policy.CanReadAsync(obj!, nobody, default)); Assert.True(await policy.CanUploadAsync("dyn:" + code, nobody, default));
            }

            // 刪除資料：檔案一併刪除
            await admin.DeleteAsync($"/dyn/data/{code}/{id}");
            Assert.Contains("不存在", await Err(await admin.GetAsync($"/storage/file/{f1.Id}")));
            Assert.Contains("不存在", await Err(await admin.GetAsync($"/storage/file/{f4.Id}")));
        }
        finally
        {
            await admin.PutAsJsonAsync("/storage/config", new { provider = "local", maxSizeMb = 50 });
            try { Directory.Delete(root, true); } catch (IOException) { }
        }
    }

    // ================================================================ 選單掛載目錄
    [Fact]
    public async Task Form_menus_can_be_mounted_under_a_chosen_directory_and_moved_later()
    {
        var (app, admin) = await Start();
        var dirs = (await J(await admin.GetAsync("/dyn/form/menuDirs"))).GetProperty("data").EnumerateArray().ToList();
        Assert.Contains(dirs, d => d.GetProperty("name").GetString()!.Contains("自訂表單"));
        var sys = dirs.First(d => d.GetProperty("name").GetString() == "系統管理").GetProperty("id").GetInt64();
        var dyn = dirs.First(d => d.GetProperty("name").GetString() == "自訂表單").GetProperty("id").GetInt64();

        async Task<long> ParentOf(string code)
        {
            using var scope = app.Services.CreateScope();
            var core = scope.ServiceProvider.GetRequiredService<MarkKe.Data.MarkKeDbContext>();
            return await core.SysMenus.Where(m => m.Perms == $"dyn:{code}:list").Select(m => m.ParentId).SingleAsync();
        }

        Assert.Contains("不存在", await Err(await admin.PostAsync($"/dyn/form/{await Design(admin, new { code = Code("mnx"), name = "壞", kind = "single", menuParentId = 987654, fields = new object[] { F("a", "甲") } }, publish: false)}/publish", null)));

        var code = Code("mnt");
        var id = await Design(admin, new { code, name = "掛載", kind = "single", menuParentId = sys, fields = new object[] { F("a", "甲") } });
        Assert.Equal(sys, await ParentOf(code));

        // 沒選 = 預設目錄；改選後再發布會搬過去
        var other = Code("mnd");
        await Design(admin, new { code = other, name = "預設", kind = "single", fields = new object[] { F("a", "甲") } });
        Assert.Equal(dyn, await ParentOf(other));
        await Design(admin, new { code, name = "掛載", kind = "single", menuParentId = (long?)null, fields = new object[] { F("a", "甲") } });
        Assert.Equal(dyn, await ParentOf(code));
        await Design(admin, new { code, name = "掛載", kind = "single", menuParentId = sys, fields = new object[] { F("a", "甲") } });
        Assert.Equal(sys, await ParentOf(code));
    }
}
