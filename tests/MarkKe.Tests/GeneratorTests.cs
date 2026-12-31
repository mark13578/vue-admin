using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MarkKe.Data;

namespace MarkKe.Tests;

public class GeneratorTests : IClassFixture<ApiFactory>
{
    private readonly ApiFactory _factory;
    public GeneratorTests(ApiFactory factory) => _factory = factory;

    private static async Task<JsonElement> J(HttpResponseMessage r) => await r.Content.ReadFromJsonAsync<JsonElement>();
    private static int Code(JsonElement j) => j.GetProperty("code").GetInt32();

    /// <summary>GET 並要求 code=200，失敗時把伺服器訊息帶進斷言，方便診斷。</summary>
    private static async Task<JsonElement> Data(HttpClient c, string url)
    {
        var j = await J(await c.GetAsync(url));
        Assert.True(Code(j) == 200, $"GET {url} 失敗：{j}");
        return j.GetProperty("data");
    }

    // 建表語法依資料庫而異（測試用的 SQL 由使用者提供，產生器原樣執行）
    private static readonly string BookSql = (Environment.GetEnvironmentVariable("MARKKE_TEST_PROVIDER") ?? "sqlite").ToLowerInvariant() switch
    {
        "mysql" => "CREATE TABLE demo_book (id BIGINT AUTO_INCREMENT PRIMARY KEY, title VARCHAR(200) NOT NULL, author VARCHAR(100), price DECIMAL(10,2), status CHAR(1), publish_date DATE, stock INT, remark TEXT)",
        "sqlserver" => "CREATE TABLE demo_book (id BIGINT IDENTITY(1,1) PRIMARY KEY, title NVARCHAR(200) NOT NULL, author NVARCHAR(100), price DECIMAL(10,2), status CHAR(1), publish_date DATE, stock INT, remark NVARCHAR(MAX))",
        "postgresql" => "CREATE TABLE demo_book (id BIGSERIAL PRIMARY KEY, title VARCHAR(200) NOT NULL, author VARCHAR(100), price DECIMAL(10,2), status CHAR(1), publish_date DATE, stock INT, remark TEXT)",
        _ => "CREATE TABLE demo_book (id INTEGER PRIMARY KEY AUTOINCREMENT, title TEXT NOT NULL, author TEXT, price DECIMAL(10,2), status CHAR(1), publish_date DATE, stock INT, remark TEXT)"
    };

    /// <summary>測試用的建表語句以 SQLite 寫成，這裡轉成目前測試資料庫的語法（主鍵／外鍵一律 64 位元整數）。</summary>
    private static string Sql(string sqlite) => (Environment.GetEnvironmentVariable("MARKKE_TEST_PROVIDER") ?? "sqlite").ToLowerInvariant() switch
    {
        "mysql" => sqlite.Replace("INTEGER PRIMARY KEY AUTOINCREMENT", "BIGINT AUTO_INCREMENT PRIMARY KEY").Replace("parent_id INTEGER", "parent_id BIGINT").Replace("order_id INTEGER", "order_id BIGINT").Replace("name TEXT", "name VARCHAR(100)").Replace("title TEXT", "title VARCHAR(200)"),
        "sqlserver" => sqlite.Replace("INTEGER PRIMARY KEY AUTOINCREMENT", "BIGINT IDENTITY(1,1) PRIMARY KEY").Replace("parent_id INTEGER", "parent_id BIGINT").Replace("order_id INTEGER", "order_id BIGINT").Replace("name TEXT", "name NVARCHAR(100)").Replace("title TEXT", "title NVARCHAR(200)"),
        "postgresql" => sqlite.Replace("INTEGER PRIMARY KEY AUTOINCREMENT", "BIGSERIAL PRIMARY KEY").Replace("parent_id INTEGER", "parent_id BIGINT").Replace("order_id INTEGER", "order_id BIGINT"),
        _ => sqlite
    };

    /// <summary>每個測試用不同資料表名，避免互相影響（同一個 fixture 共用資料庫）。</summary>
    private async Task<(HttpClient c, long tableId, string name)> ImportBookAsync(string name)
    {
        var c = await _factory.CreateAdminClientAsync();
        var r = await J(await c.PostAsync("/tool/gen/createTable?sql=" + Uri.EscapeDataString(BookSql.Replace("demo_book", name)), null));
        Assert.True(Code(r) == 200, r.ToString());
        var row = (await J(await c.GetAsync($"/tool/gen/list?tableName={name}"))).GetProperty("rows")[0];
        return (c, row.GetProperty("tableId").GetInt64(), name);
    }

    [Fact]
    public async Task CreateTable_imports_columns_with_sensible_defaults()
    {
        var (c, id, _) = await ImportBookAsync("demo_a_book");
        var info = await Data(c, $"/tool/gen/{id}");
        var cols = info.GetProperty("rows").EnumerateArray().ToDictionary(x => x.GetProperty("columnName").GetString()!);

        Assert.Equal(8, cols.Count);
        Assert.Equal("1", cols["id"].GetProperty("isPk").GetString());
        Assert.Equal("1", cols["id"].GetProperty("isIncrement").GetString());
        Assert.Equal("Long", cols["id"].GetProperty("javaType").GetString());
        Assert.Equal("0", cols["id"].GetProperty("isInsert").GetString());
        Assert.Equal("BigDecimal", cols["price"].GetProperty("javaType").GetString());
        Assert.Equal("Date", cols["publish_date"].GetProperty("javaType").GetString());
        Assert.Equal("datetime", cols["publish_date"].GetProperty("htmlType").GetString());
        Assert.Equal("Integer", cols["stock"].GetProperty("javaType").GetString());
        Assert.Equal("1", cols["title"].GetProperty("isRequired").GetString());
        Assert.Equal("LIKE", cols["title"].GetProperty("queryType").GetString());
        Assert.Equal("textarea", cols["remark"].GetProperty("htmlType").GetString());
        Assert.Equal("publishDate", cols["publish_date"].GetProperty("javaField").GetString());
        Assert.Equal("DemoABook", info.GetProperty("info").GetProperty("className").GetString());

        // 已匯入的表不會再出現在「可匯入」清單；gen_ 內部表也不會
        var db = await J(await c.GetAsync("/tool/gen/db/list?pageSize=100"));
        var names = db.GetProperty("rows").EnumerateArray().Select(x => x.GetProperty("tableName").GetString()).ToList();
        Assert.DoesNotContain("demo_a_book", names);
        Assert.DoesNotContain(names, n => n!.StartsWith("gen_"));
        Assert.Contains("sys_user", names);
    }

    [Theory]
    [InlineData("CREATE TABLE a1 (id INTEGER); DROP TABLE sys_user")]   // 多語句
    [InlineData("CREATE TABLE sys_evil (id INTEGER)")]                  // 保留前綴
    [InlineData("CREATE TABLE gen_evil (id INTEGER)")]
    [InlineData("CREATE TABLE copy_users AS SELECT * FROM sys_user")]   // CTAS 竊取資料
    [InlineData("DROP TABLE sys_user")]
    [InlineData("CREATE TABLE x1 (id INTEGER) -- comment")]
    [InlineData("INSERT INTO sys_user (user_name) VALUES ('x')")]
    public async Task CreateTable_rejects_dangerous_sql(string sql)
    {
        var c = await _factory.CreateAdminClientAsync();
        var r = await J(await c.PostAsync("/tool/gen/createTable?sql=" + Uri.EscapeDataString(sql), null));
        Assert.NotEqual(200, Code(r));
        Assert.Equal(2, (await J(await c.GetAsync("/system/user/list"))).GetProperty("total").GetInt32()); // 資料仍在
    }

    [Fact]
    public async Task Preview_returns_all_six_files_and_frontend_tab_labels_are_derivable()
    {
        var (c, id, _) = await ImportBookAsync("demo_b_book");
        var data = await Data(c, $"/tool/gen/preview/{id}");
        var labels = data.EnumerateObject().Select(p =>
            { var k = p.Name; return k.Substring(k.LastIndexOf('/') + 1, k.IndexOf(".vm", StringComparison.Ordinal) - k.LastIndexOf('/') - 1); }).ToList();
        Assert.Equal(new[] { "domain.cs", "service.cs", "controller.cs", "api.js", "index.vue", "sql" }, labels);

        var entity = data.GetProperty("vm/csharp/domain.cs.vm").GetString()!;
        Assert.Contains("[Table(\"demo_b_book\")]", entity);
        Assert.Contains("public long Id { get; set; }", entity);       // 主鍵非 null
        Assert.Contains("public decimal? Price { get; set; }", entity); // 非主鍵可為 null
        Assert.Contains("public DateTime? PublishDate { get; set; }", entity);

        var ctrl = data.GetProperty("vm/csharp/controller.cs.vm").GetString()!;
        Assert.Contains("[Route(\"system/book\")]", ctrl);
        Assert.Contains("[RequirePermission(\"system:book:list\")]", ctrl);
    }

    [Fact]
    public async Task Generated_output_has_clean_whitespace()
    {
        var (c, id, _) = await ImportBookAsync("demo_w_book");
        var data = await Data(c, $"/tool/gen/preview/{id}");
        foreach (var p in data.EnumerateObject())
        {
            var text = p.Value.GetString()!;
            Assert.DoesNotMatch(@"[ \t]+\n", text);          // 無尾端空白
            Assert.DoesNotContain("\n\n\n", text);           // 無連續兩個以上空行
            Assert.DoesNotContain("\r", text);
        }
        // Vue 片段的縮排要與範本對齊：el-form-item 必須與相鄰項目同層
        var vue = data.GetProperty("vm/vue/index.vue.vm").GetString()!;
        var lines = vue.Split('\n').Where(l => l.TrimStart().StartsWith("<el-form-item label=")).Select(l => l.Length - l.TrimStart().Length).ToList();
        Assert.NotEmpty(lines);
        Assert.All(lines.Take(3), n => Assert.Equal(lines[0], n));
    }

    [Fact]
    public async Task Generated_csharp_compiles_against_the_solution()
    {
        var (c, id, _) = await ImportBookAsync("demo_c_book");
        // 把 price 設為 BETWEEN、status 設為 EQ 以涵蓋更多分支
        var info = await Data(c, $"/tool/gen/{id}");
        var table = JsonSerializer.Deserialize<Dictionary<string, object?>>(info.GetProperty("info").GetRawText())!;
        var cols = JsonSerializer.Deserialize<List<Dictionary<string, object?>>>(info.GetProperty("rows").GetRawText())!;
        foreach (var col in cols)
        {
            var n = col["columnName"]?.ToString();
            if (n == "price") { col["isQuery"] = "1"; col["queryType"] = "BETWEEN"; }
            if (n == "status") { col["isQuery"] = "1"; col["queryType"] = "EQ"; col["htmlType"] = "select"; col["dictType"] = "sys_normal_disable"; }
            if (n == "stock") { col["isQuery"] = "1"; col["queryType"] = "GTE"; }
            if (n == "publish_date") { col["isQuery"] = "1"; col["queryType"] = "BETWEEN"; }
        }
        table["columns"] = cols;
        Assert.Equal(200, Code(await J(await c.PutAsJsonAsync("/tool/gen", table))));

        var data = await Data(c, $"/tool/gen/preview/{id}");
        var trees = new[] { "vm/csharp/domain.cs.vm", "vm/csharp/service.cs.vm", "vm/csharp/controller.cs.vm" }
            .Select(k => CSharpSyntaxTree.ParseText(data.GetProperty(k).GetString()!)).ToList();
        // 真實專案啟用 ImplicitUsings（Microsoft.NET.Sdk / Web），此處補上等價的全域 using
        trees.Add(CSharpSyntaxTree.ParseText(
            "global using System; global using System.Collections.Generic; global using System.IO; global using System.Linq; " +
            "global using System.Net.Http; global using System.Threading; global using System.Threading.Tasks;"));

        var tpa = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator);
        var refs = tpa.Select(p => MetadataReference.CreateFromFile(p)).ToList();
        var compilation = CSharpCompilation.Create("GeneratedCheck", trees, refs,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));
        var errors = compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).Select(d => d.ToString()).ToList();
        Assert.True(errors.Count == 0, "產生的程式碼無法編譯：\n" + string.Join("\n", errors));
    }

    [Fact]
    public async Task Update_persists_column_settings_and_changes_output()
    {
        var (c, id, _) = await ImportBookAsync("demo_d_book");
        var info = await Data(c, $"/tool/gen/{id}");
        var table = JsonSerializer.Deserialize<Dictionary<string, object?>>(info.GetProperty("info").GetRawText())!;
        var cols = JsonSerializer.Deserialize<List<Dictionary<string, object?>>>(info.GetProperty("rows").GetRawText())!;
        cols.Single(x => x["columnName"]!.ToString() == "price")["isQuery"] = "1";
        cols.Single(x => x["columnName"]!.ToString() == "price")["queryType"] = "BETWEEN";
        table["columns"] = cols;
        table["functionName"] = "書籍管理";
        table["parentMenuId"] = "3";
        table["formColNum"] = 2;
        Assert.Equal(200, Code(await J(await c.PutAsJsonAsync("/tool/gen", table))));

        var again = (await Data(c, $"/tool/gen/{id}")).GetProperty("info");
        Assert.Equal("書籍管理", again.GetProperty("functionName").GetString());
        Assert.Equal("3", again.GetProperty("parentMenuId").GetString());   // 由 options 還原
        Assert.Equal(2, again.GetProperty("formColNum").GetInt32());

        var prev = await Data(c, $"/tool/gen/preview/{id}");
        Assert.Contains("beginPrice", prev.GetProperty("vm/csharp/service.cs.vm").GetString());
        Assert.Contains("書籍管理", prev.GetProperty("vm/vue/index.vue.vm").GetString());
        Assert.Contains("'書籍管理', 3, 1, 'book'", prev.GetProperty("vm/sql/sql.vm").GetString());   // parent_menu_id 來自 options
    }

    [Theory]
    [InlineData("className", "bad name")]
    [InlineData("className", "lower")]
    [InlineData("packageName", "Evil;System")]
    [InlineData("moduleName", "../x")]
    [InlineData("businessName", "a b")]
    public async Task Update_rejects_unsafe_identifiers(string field, string value)
    {
        var (c, id, _) = await ImportBookAsync("demo_unsafe_" + Math.Abs((field + value).GetHashCode()));
        var info = await Data(c, $"/tool/gen/{id}");
        var table = JsonSerializer.Deserialize<Dictionary<string, object?>>(info.GetProperty("info").GetRawText())!;
        table["columns"] = JsonSerializer.Deserialize<List<Dictionary<string, object?>>>(info.GetProperty("rows").GetRawText());
        table[field] = value;
        Assert.NotEqual(200, Code(await J(await c.PutAsJsonAsync("/tool/gen", table))));
        // 未儲存：原值不變
        var after = (await Data(c, $"/tool/gen/{id}")).GetProperty("info");
        Assert.NotEqual(value, after.GetProperty(field).GetString());
    }

    [Fact]
    public async Task GenCode_writes_only_under_output_root()
    {
        var (c, id, name) = await ImportBookAsync("demo_e_book");
        var info = await Data(c, $"/tool/gen/{id}");
        var table = JsonSerializer.Deserialize<Dictionary<string, object?>>(info.GetProperty("info").GetRawText())!;
        table["columns"] = JsonSerializer.Deserialize<List<Dictionary<string, object?>>>(info.GetProperty("rows").GetRawText());

        foreach (var evil in new[] { "../../escape", "..\\..\\escape", Path.Combine(Path.GetTempPath(), "outside-root") })
        {
            table["genType"] = "1"; table["genPath"] = evil;
            Assert.Equal(200, Code(await J(await c.PutAsJsonAsync("/tool/gen", table))));
            Assert.NotEqual(200, Code(await J(await c.GetAsync($"/tool/gen/genCode/{name}"))));
        }
        Assert.False(Directory.Exists(Path.Combine(Path.GetTempPath(), "outside-root")));

        table["genPath"] = "/my/out";
        Assert.Equal(200, Code(await J(await c.PutAsJsonAsync("/tool/gen", table))));
        Assert.Equal(200, Code(await J(await c.GetAsync($"/tool/gen/genCode/{name}"))));
        var dir = Path.Combine(_factory.GeneratorRoot, "my", "out");
        Assert.True(File.Exists(Path.Combine(dir, "MarkKe.Data", "Entities", "DemoEBook.cs")));
        Assert.True(File.Exists(Path.Combine(dir, "ui", "src", "views", "system", "book", "index.vue")));
    }

    [Fact]
    public async Task Zip_download_contains_all_files()
    {
        var (c, _, name) = await ImportBookAsync("demo_f_book");
        var bytes = await c.GetByteArrayAsync($"/tool/gen/batchGenCode?tables={name}");
        using var zip = new global::System.IO.Compression.ZipArchive(new MemoryStream(bytes));
        var entries = zip.Entries.Select(e => e.FullName).ToList();
        Assert.Contains("MarkKe.Data/Entities/DemoFBook.cs", entries);
        Assert.Contains("MarkKe.System/Services/DemoFBookService.cs", entries);
        Assert.Contains("MarkKe.Admin/Controllers/DemoFBookController.cs", entries);
        Assert.Equal(6, entries.Count);
    }

    [Fact]
    public async Task SynchDb_adds_new_columns_and_keeps_user_settings()
    {
        var (c, id, name) = await ImportBookAsync("demo_g_book");
        // 使用者把 author 設成必填
        var info = await Data(c, $"/tool/gen/{id}");
        var table = JsonSerializer.Deserialize<Dictionary<string, object?>>(info.GetProperty("info").GetRawText())!;
        var cols = JsonSerializer.Deserialize<List<Dictionary<string, object?>>>(info.GetProperty("rows").GetRawText())!;
        cols.Single(x => x["columnName"]!.ToString() == "author")["columnComment"] = "作者姓名";
        table["columns"] = cols;
        Assert.Equal(200, Code(await J(await c.PutAsJsonAsync("/tool/gen", table))));

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<MarkKeDbContext>();
#pragma warning disable EF1002 // 測試內自行產生的資料表名稱，DDL 無法參數化
            await db.Database.ExecuteSqlRawAsync($"ALTER TABLE {name} ADD COLUMN isbn TEXT");
#pragma warning restore EF1002
        }
        Assert.Equal(200, Code(await J(await c.GetAsync($"/tool/gen/synchDb/{name}"))));

        var rows = (await Data(c, $"/tool/gen/{id}")).GetProperty("rows").EnumerateArray().ToList();
        Assert.Equal(9, rows.Count);
        Assert.Contains(rows, r => r.GetProperty("columnName").GetString() == "isbn");
        Assert.Equal("作者姓名", rows.Single(r => r.GetProperty("columnName").GetString() == "author").GetProperty("columnComment").GetString());
    }

    [Fact]
    public async Task Sub_template_without_sub_table_is_saved_but_generation_is_rejected()
    {
        var (c, id, _) = await ImportBookAsync("demo_h_book");
        var info = await Data(c, $"/tool/gen/{id}");
        var table = JsonSerializer.Deserialize<Dictionary<string, object?>>(info.GetProperty("info").GetRawText())!;
        table["columns"] = JsonSerializer.Deserialize<List<Dictionary<string, object?>>>(info.GetProperty("rows").GetRawText());
        table["tplCategory"] = "sub";
        Assert.Equal(200, Code(await J(await c.PutAsJsonAsync("/tool/gen", table))));
        var prev = await J(await c.GetAsync($"/tool/gen/preview/{id}"));
        Assert.NotEqual(200, Code(prev));
        Assert.Contains("必須設定", prev.GetProperty("msg").GetString());
    }

    // ------------------------------------------------------------------ 樹表
    private static readonly string CatSql = Sql(
        "CREATE TABLE demo_cat (id INTEGER PRIMARY KEY AUTOINCREMENT, parent_id INTEGER, name TEXT NOT NULL, sort INT, status CHAR(1))");

    /// <summary>匯入類目表並設成樹表；configure 可改寫設定（預設：id / parent_id / name）。</summary>
    private async Task<(HttpClient c, long id)> ImportTreeAsync(string name, Action<Dictionary<string, object?>>? configure = null)
    {
        var c = await _factory.CreateAdminClientAsync();
        var r = await J(await c.PostAsync("/tool/gen/createTable?sql=" + Uri.EscapeDataString(CatSql.Replace("demo_cat", name)), null));
        Assert.Equal(200, Code(r));
        var id = (await J(await c.GetAsync($"/tool/gen/list?tableName={name}"))).GetProperty("rows")[0].GetProperty("tableId").GetInt64();
        var info = await Data(c, $"/tool/gen/{id}");
        var table = JsonSerializer.Deserialize<Dictionary<string, object?>>(info.GetProperty("info").GetRawText())!;
        table["columns"] = JsonSerializer.Deserialize<List<Dictionary<string, object?>>>(info.GetProperty("rows").GetRawText());
        table["tplCategory"] = "tree";
        table["treeCode"] = "id"; table["treeParentCode"] = "parent_id"; table["treeName"] = "name";
        configure?.Invoke(table);
        Assert.Equal(200, Code(await J(await c.PutAsJsonAsync("/tool/gen", table))));   // 儲存本身不要求樹設定完整
        return (c, id);
    }

    [Fact]
    public async Task Tree_preview_generates_tree_specific_code_that_compiles()
    {
        var (c, id) = await ImportTreeAsync("demo_t_cat");
        var data = await Data(c, $"/tool/gen/preview/{id}");

        var svc = data.GetProperty("vm/csharp/service.cs.vm").GetString()!;
        Assert.Contains("SelectListAsync", svc);
        Assert.Contains("存在下級資料，不允許刪除", svc);
        Assert.Contains("CheckParentAsync", svc);
        Assert.DoesNotContain("PageQuery", svc);

        var ctrl = data.GetProperty("vm/csharp/controller.cs.vm").GetString()!;
        Assert.DoesNotContain("PageQuery", ctrl);

        var vue = data.GetProperty("vm/vue/index.vue.vm").GetString()!;
        Assert.Contains("el-tree-select", vue);
        Assert.Contains("row-key=\"id\"", vue);
        Assert.Contains("handleTree(response.data, \"id\", \"parentId\")", vue);
        Assert.DoesNotContain("<pagination", vue);
        Assert.DoesNotContain("selection-change", vue);
        // 名稱欄位排第一，樹的展開箭頭才會出現在它身上
        Assert.True(vue.IndexOf("prop=\"name\"", StringComparison.Ordinal) < vue.IndexOf("prop=\"sort\"", StringComparison.Ordinal));
        // 上級欄位只出現在樹選擇器，不會再重複產生一個一般輸入框
        Assert.DoesNotContain("v-model=\"form.parentId\" placeholder", vue);

        foreach (var p in data.EnumerateObject())
        {
            var text = p.Value.GetString()!;
            Assert.DoesNotMatch(@"[ \t]+\n", text);
            Assert.DoesNotContain("\n\n\n", text);
        }

        var trees = new[] { "vm/csharp/domain.cs.vm", "vm/csharp/service.cs.vm", "vm/csharp/controller.cs.vm" }
            .Select(k => CSharpSyntaxTree.ParseText(data.GetProperty(k).GetString()!)).ToList();
        trees.Add(CSharpSyntaxTree.ParseText(
            "global using System; global using System.Collections.Generic; global using System.IO; global using System.Linq; " +
            "global using System.Net.Http; global using System.Threading; global using System.Threading.Tasks;"));
        var refs = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator).Select(p => MetadataReference.CreateFromFile(p)).ToList();
        var compilation = CSharpCompilation.Create("GeneratedTreeCheck", trees, refs,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));
        var errors = compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).Select(d => d.ToString()).ToList();
        Assert.True(errors.Count == 0, "產生的樹表程式碼無法編譯：\n" + string.Join("\n", errors));
    }

    [Fact]
    public async Task Tree_parent_column_is_forced_editable_and_name_column_forced_into_list()
    {
        // 匯入時 parent_id 的「新增／修改」預設為 1，這裡手動關掉，產生器仍須讓它可編輯
        var (c, id) = await ImportTreeAsync("demo_f_cat", t =>
        {
            foreach (var col in (List<Dictionary<string, object?>>)t["columns"]!)
            {
                var n = col["columnName"]?.ToString();
                if (n == "parent_id") { col["isInsert"] = "0"; col["isEdit"] = "0"; }
                if (n == "name") col["isList"] = "0";
            }
        });
        var data = await Data(c, $"/tool/gen/preview/{id}");
        Assert.Contains("existing.ParentId = entity.ParentId;", data.GetProperty("vm/csharp/service.cs.vm").GetString());
        Assert.Contains("prop=\"name\"", data.GetProperty("vm/vue/index.vue.vm").GetString());
    }

    [Theory]
    [InlineData("none", "樹表必須設定")]
    [InlineData("code_not_pk", "必須是主鍵")]
    [InlineData("parent_is_pk", "不可與主鍵相同")]
    [InlineData("parent_type", "型別必須與主鍵相同")]
    [InlineData("missing_col", "不存在")]
    public async Task Tree_generation_rejects_bad_configuration(string kind, string expected)
    {
        var name = "demo_v" + kind.Replace("_", "") + "_cat";
        var (c, id) = await ImportTreeAsync(name, t =>
        {
            switch (kind)
            {
                case "none": t["treeCode"] = null; t["treeParentCode"] = null; t["treeName"] = null; break;
                case "code_not_pk": t["treeCode"] = "sort"; break;
                case "parent_is_pk": t["treeParentCode"] = "id"; break;
                case "parent_type": t["treeParentCode"] = "name"; break;
                case "missing_col": t["treeName"] = "nope"; break;
            }
        });
        var j = await J(await c.GetAsync($"/tool/gen/preview/{id}"));
        Assert.NotEqual(200, Code(j));
        Assert.Contains(expected, j.GetProperty("msg").GetString());
    }

    // ------------------------------------------------------------------ 主子表
    private async Task<(HttpClient c, long mainId, string main, string sub)> ImportMasterDetailAsync(string key, Action<Dictionary<string, object?>>? configure = null, bool importSub = true)
    {
        var main = $"demo_{key}_ord"; var sub = $"demo_{key}_item";
        var c = await _factory.CreateAdminClientAsync();
        Assert.Equal(200, Code(await J(await c.PostAsync("/tool/gen/createTable?sql=" + Uri.EscapeDataString(Sql(
            $"CREATE TABLE {main} (id INTEGER PRIMARY KEY AUTOINCREMENT, title TEXT NOT NULL, status CHAR(1))")), null))));
        if (importSub)
            Assert.Equal(200, Code(await J(await c.PostAsync("/tool/gen/createTable?sql=" + Uri.EscapeDataString(Sql(
                $"CREATE TABLE {sub} (id INTEGER PRIMARY KEY AUTOINCREMENT, order_id INTEGER, name TEXT NOT NULL, qty INT, shipped_on DATE)")), null))));
        var id = (await J(await c.GetAsync($"/tool/gen/list?tableName={main}"))).GetProperty("rows")[0].GetProperty("tableId").GetInt64();
        var info = await Data(c, $"/tool/gen/{id}");
        var table = JsonSerializer.Deserialize<Dictionary<string, object?>>(info.GetProperty("info").GetRawText())!;
        table["columns"] = JsonSerializer.Deserialize<List<Dictionary<string, object?>>>(info.GetProperty("rows").GetRawText());
        table["tplCategory"] = "sub"; table["subTableName"] = sub; table["subTableFkName"] = "order_id";
        configure?.Invoke(table);
        Assert.Equal(200, Code(await J(await c.PutAsJsonAsync("/tool/gen", table))));
        return (c, id, main, sub);
    }

    [Fact]
    public async Task Sub_info_includes_columns_of_all_tables_for_the_fk_dropdown()
    {
        var (c, id, _, sub) = await ImportMasterDetailAsync("i");
        var tables = (await Data(c, $"/tool/gen/{id}")).GetProperty("tables").EnumerateArray().ToList();
        var subTable = tables.Single(t => t.GetProperty("tableName").GetString() == sub);
        var names = subTable.GetProperty("columns").EnumerateArray().Select(x => x.GetProperty("columnName").GetString()).ToList();
        Assert.Contains("order_id", names);
    }

    [Fact]
    public async Task Sub_preview_generates_seven_files_and_code_that_compiles()
    {
        var (c, id, _, _) = await ImportMasterDetailAsync("p");
        var data = await Data(c, $"/tool/gen/preview/{id}");
        var keys = data.EnumerateObject().Select(p => p.Name).ToList();
        Assert.Equal(new[] { "vm/csharp/domain.cs.vm", "vm/csharp/sub-domain.cs.vm", "vm/csharp/service.cs.vm", "vm/csharp/controller.cs.vm", "vm/js/api.js.vm", "vm/vue/index.vue.vm", "vm/sql/sql.vm" }, keys);

        var main = data.GetProperty("vm/csharp/domain.cs.vm").GetString()!;
        Assert.Contains("[NotMapped]", main);
        Assert.Contains("public List<DemoPItem> DemoPItemList { get; set; } = new();", main);
        var subEntity = data.GetProperty("vm/csharp/sub-domain.cs.vm").GetString()!;
        Assert.Contains("[Table(\"demo_p_item\")]", subEntity);
        Assert.Contains("public long? OrderId { get; set; }", subEntity);
        Assert.DoesNotContain("NotMapped]\n    public List", subEntity);      // 子實體本身沒有子清單

        var svc = data.GetProperty("vm/csharp/service.cs.vm").GetString()!;
        Assert.Contains("BeginTransactionAsync", svc);
        Assert.Contains("ChangeTracker.Clear()", svc);
        Assert.Contains("s.OrderId = id;", svc);
        Assert.Contains("s.Id = default;", svc);                                 // 自增主鍵由資料庫重新產生

        var ctrl = data.GetProperty("vm/csharp/controller.cs.vm").GetString()!;
        Assert.Contains("DemoPItemList.Any(s => string.IsNullOrWhiteSpace(s.Name))", ctrl);   // 子表必填檢查

        var vue = data.GetProperty("vm/vue/index.vue.vm").GetString()!;
        Assert.Contains("data.demoPItemList = subList.value", vue);
        Assert.Contains("subList.value = response.data.demoPItemList || []", vue);
        Assert.Contains("v-model=\"scope.row.name\"", vue);
        Assert.Contains("v-model=\"scope.row.shippedOn\"", vue);               // 日期欄位用日期選擇器
        Assert.DoesNotContain("scope.row.orderId", vue);                         // 外鍵不出現在子表格
        Assert.DoesNotMatch(@"scope\.row\.id\b", vue);                           // 主鍵也不出現

        foreach (var p in data.EnumerateObject())
        {
            var text = p.Value.GetString()!;
            Assert.DoesNotMatch(@"[ \t]+\n", text);
            Assert.DoesNotContain("\n\n\n", text);
        }

        var trees = new[] { "vm/csharp/domain.cs.vm", "vm/csharp/sub-domain.cs.vm", "vm/csharp/service.cs.vm", "vm/csharp/controller.cs.vm" }
            .Select(k => CSharpSyntaxTree.ParseText(data.GetProperty(k).GetString()!)).ToList();
        trees.Add(CSharpSyntaxTree.ParseText(
            "global using System; global using System.Collections.Generic; global using System.IO; global using System.Linq; " +
            "global using System.Net.Http; global using System.Threading; global using System.Threading.Tasks;"));
        var refs = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator).Select(p => MetadataReference.CreateFromFile(p)).ToList();
        var compilation = CSharpCompilation.Create("GeneratedSubCheck", trees, refs,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));
        var errors = compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).Select(d => d.ToString()).ToList();
        Assert.True(errors.Count == 0, "產生的主子表程式碼無法編譯：\n" + string.Join("\n", errors));
    }

    [Fact]
    public async Task Sub_zip_contains_both_entities()
    {
        var (c, _, main, _) = await ImportMasterDetailAsync("z");
        var bytes = await c.GetByteArrayAsync($"/tool/gen/batchGenCode?tables={main}");
        using var zip = new global::System.IO.Compression.ZipArchive(new MemoryStream(bytes));
        var names = zip.Entries.Select(e => e.FullName).ToList();
        Assert.Equal(7, names.Count);
        Assert.Contains("MarkKe.Data/Entities/DemoZOrd.cs", names);
        Assert.Contains("MarkKe.Data/Entities/DemoZItem.cs", names);
    }

    [Theory]
    [InlineData("noparam", "必須設定")]
    [InlineData("notimported", "尚未匯入")]
    [InlineData("self", "不可與主表相同")]
    [InlineData("nofk", "沒有關聯欄位")]
    [InlineData("fkispk", "不可是子表自己的主鍵")]
    [InlineData("fktype", "型別必須與主表主鍵相同")]
    public async Task Sub_generation_rejects_bad_configuration(string kind, string expected)
    {
        var (c, id, main, _) = await ImportMasterDetailAsync("v" + kind, t =>
        {
            switch (kind)
            {
                case "noparam": t["subTableName"] = null; t["subTableFkName"] = null; break;
                case "notimported": t["subTableName"] = "no_such_table"; break;
                case "self": t["subTableName"] = t["tableName"]; break;
                case "nofk": t["subTableFkName"] = "nope"; break;
                case "fkispk": t["subTableFkName"] = "id"; break;
                case "fktype": t["subTableFkName"] = "name"; break;
            }
        });
        var j = await J(await c.GetAsync($"/tool/gen/preview/{id}"));
        Assert.NotEqual(200, Code(j));
        Assert.Contains(expected, j.GetProperty("msg").GetString());
    }
}
