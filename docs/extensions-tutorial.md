# 教學：做一個「客戶管理」擴充模組

這份教學從零帶你做一個完整的模組：**有自己的資料表、新增／查詢／修改／刪除、選單與按鈕權限、前端頁面、租戶隔離**，最後放進伺服器跑起來。

完整可執行的程式碼在 [`samples/MarkKe.Sample.Crm`](../samples/MarkKe.Sample.Crm)（後端）與 `ui/src/views/custom/crm/`（前端），並有自動測試保證它能運作。規則與參考請看 [extensions.md](extensions.md)。

## 先搞清楚：哪些要改核心、哪些不用

| 你要做的事 | 要改 MarkKe 核心嗎？ | 要重新建置前端嗎？ |
|---|---|---|
| 新增資料表、API、業務邏輯 | 不用，做成模組 `.dll` | 不用 |
| 新增選單與權限 | 不用，模組啟動時自動補 | 不用 |
| 新增頁面 | 不用，頁面放 `views/custom/` | **要**（一次） |

**不要直接改 `src/` 裡的核心程式**：改了就無法乾淨地升級。所有客製都放在模組與 `views/custom/`。

## 開始之前

- 已安裝 .NET 10 SDK（開發才需要，伺服器上不需要）。
- 有這個專案的原始碼（要引用 `MarkKe.Common`、`MarkKe.Data`、`MarkKe.Framework`）。
- 要做前端頁面時，需要 Node.js（`ui/` 資料夾）。

## 步驟 1：建立專案

在 `samples/` 旁邊（或任何位置）建立類別庫專案，`MyCrm.csproj`：

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
  </PropertyGroup>

  <ItemGroup>
    <FrameworkReference Include="Microsoft.AspNetCore.App" />
  </ItemGroup>

  <ItemGroup>
    <!-- Private=false：執行時由主程式提供，不要把 MarkKe 自己的 .dll 複製進模組 -->
    <ProjectReference Include="..\..\src\MarkKe.Common\MarkKe.Common.csproj"><Private>false</Private></ProjectReference>
    <ProjectReference Include="..\..\src\MarkKe.Data\MarkKe.Data.csproj"><Private>false</Private></ProjectReference>
    <ProjectReference Include="..\..\src\MarkKe.Framework\MarkKe.Framework.csproj"><Private>false</Private></ProjectReference>
  </ItemGroup>
</Project>
```

## 步驟 2：資料表與 DbContext

模組用自己的 `DbContext`，連到跟 MarkKe 同一個資料庫。`TenantId` 欄位加上查詢過濾器，就能讓每個租戶只看到自己的客戶（不用多租戶也可以保留，單租戶時全部都是租戶 1）。

```csharp
[Table("crm_customer")]
public class CrmCustomer
{
    [Key, Column("customer_id")] public long CustomerId { get; set; }
    [Column("tenant_id")] public long TenantId { get; set; }
    [Column("customer_name"), MaxLength(100)] public string CustomerName { get; set; } = "";
    [Column("phone"), MaxLength(30)] public string? Phone { get; set; }
    [Column("email"), MaxLength(100)] public string? Email { get; set; }
    [Column("status"), MaxLength(1)] public string Status { get; set; } = "0";   // 0 正常、1 停用
    [Column("create_by"), MaxLength(64)] public string? CreateBy { get; set; }
    [Column("create_time")] public DateTime? CreateTime { get; set; }
    [Column("update_by"), MaxLength(64)] public string? UpdateBy { get; set; }
    [Column("update_time")] public DateTime? UpdateTime { get; set; }
    [Column("remark"), MaxLength(500)] public string? Remark { get; set; }
}

public class CrmDbContext : DbContext
{
    private readonly ITenantContext? _tenant;
    public CrmDbContext(DbContextOptions<CrmDbContext> options, ITenantContext? tenant = null) : base(options) => _tenant = tenant;

    public long CurrentTenantId => _tenant?.TenantId ?? TenantConstants.DefaultTenantId;
    public DbSet<CrmCustomer> Customers => Set<CrmCustomer>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
        => modelBuilder.Entity<CrmCustomer>().HasQueryFilter(x => x.TenantId == CurrentTenantId);
}
```

重點：
- 資料表名稱用自己的前綴（`crm_`），避免跟核心的 `sys_` 衝突。
- 查詢過濾器會自動加上 `WHERE tenant_id = 目前租戶`；**新增資料時要自己設 `TenantId`**（步驟 3）。

## 步驟 3：服務（業務邏輯）

```csharp
public class CustomerService
{
    private readonly CrmDbContext _db;
    public CustomerService(CrmDbContext db) => _db = db;

    public async Task AddAsync(CrmCustomer input, string operatorName)
    {
        await EnsureValidAsync(input);
        input.CustomerId = 0;
        input.TenantId = _db.CurrentTenantId;      // 資料屬於目前租戶
        input.CreateBy = operatorName;
        input.CreateTime = DateTime.UtcNow;
        _db.Customers.Add(input);
        await _db.SaveChangesAsync();
    }
    // ListAsync（分頁與搜尋）、UpdateAsync、RemoveAsync 見 CustomerService.cs
}
```

驗證失敗時丟 `ServiceException("訊息")`，框架會自動轉成 `{ code: 500, msg: "訊息" }` 回給前端，頁面會顯示這段訊息，不需要自己處理。分頁回傳用 `TableDataInfo(rows, total)`，前端的 `<pagination>` 元件剛好吃這個格式。

## 步驟 4：API（Controller）

```csharp
[Authorize]
[ApiController]
[Route("crm/customer")]
public class CustomerController : ControllerBase
{
    private readonly CustomerService _service;
    public CustomerController(CustomerService service) => _service = service;
    private string CurrentUserName => (HttpContext.Items["LoginUser"] as LoginUser)?.User.UserName ?? "unknown";

    [RequirePermission("crm:customer:list")]
    [HttpGet("list")]
    public async Task<IActionResult> List([FromQuery] CustomerQuery query, [FromQuery] PageQuery page)
        => Ok(await _service.ListAsync(query, page));

    [RequirePermission("crm:customer:add")]
    [Log(Title = "客戶管理", BusinessType = BusinessType.Insert)]    // 自動寫入「操作日誌」
    [HttpPost]
    public async Task<IActionResult> Add([FromBody] CrmCustomer customer)
    {
        await _service.AddAsync(customer, CurrentUserName);
        return Ok(AjaxResult.Success());
    }
    // Get、Edit、Remove 見 CustomerController.cs
}
```

- **不需要註冊路由**：模組載入時，Controller 自動生效。
- `[RequirePermission("…")]` 檢查登入者有沒有這個權限字串；沒有回 403。權限字串請用自己的前綴（`crm:`）。
- `[Log]` 讓這個操作出現在「系統管理 > 日誌管理 > 操作日誌」。

## 步驟 5：模組進入點（建表、補選單）

```csharp
public class CrmExtension : IMarkKeExtension
{
    public string Name => "客戶管理";
    public string Version => "1.0.0";

    public void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        services.AddDbContext<CrmDbContext>(o => o.UseMarkKeDatabase(configuration));   // 同一個資料庫
        services.AddScoped<CustomerService>();
    }

    public async Task InitializeAsync(IServiceProvider services, CancellationToken ct)
    {
        // 資料表：第一次啟動時建立，之後什麼都不做
        await ExtensionTables.EnsureCreatedAsync(services.GetRequiredService<CrmDbContext>(), ct);

        // 選單：目錄 > 頁面 > 按鈕
        var db = services.GetRequiredService<MarkKeDbContext>();
        await ExtensionMenus.EnsureAsync(db, parentMenuId: 0,
        [
            new ExtensionMenu { Name = "客戶管理", Type = "M", Path = "crm", Icon = "peoples", Order = 10, Children =
            [
                new ExtensionMenu { Name = "客戶列表", Type = "C", Path = "customer", Component = "custom/crm/customer/index",
                    Perms = "crm:customer:list", Icon = "user", Order = 1, Children =
                [
                    new ExtensionMenu { Name = "客戶查詢", Type = "F", Perms = "crm:customer:query",  Order = 1 },
                    new ExtensionMenu { Name = "客戶新增", Type = "F", Perms = "crm:customer:add",    Order = 2 },
                    new ExtensionMenu { Name = "客戶修改", Type = "F", Perms = "crm:customer:edit",   Order = 3 },
                    new ExtensionMenu { Name = "客戶刪除", Type = "F", Perms = "crm:customer:remove", Order = 4 },
                ]}
            ]}
        ], ct);
    }
}
```

說明：
- `Type`：`M` 目錄、`C` 頁面、`F` 按鈕（按鈕只是權限，不會出現在左側選單）。
- `Component = "custom/crm/customer/index"` 對應前端 `ui/src/views/custom/crm/customer/index.vue`。
- `InitializeAsync` **每次啟動都會跑**，所以必須能重複執行：`EnsureCreatedAsync` 與 `EnsureAsync` 都已處理好。已存在的選單不會被覆寫，管理員改過的名稱與排序會保留。
- 新選單會自動授權給各租戶的「租戶管理員」角色；超級管理員本來就看得到全部。若要給一般角色，管理員到「角色管理」勾選即可。

## 步驟 6：建置並放進伺服器

```powershell
dotnet build samples/MarkKe.Sample.Crm -c Release
```

把 `bin\Release\net10.0\MarkKe.Sample.Crm.dll` 複製到伺服器的 `Extensions` 資料夾（安裝版預設 `C:\Program Files\MarkKe\Extensions`），重新啟動服務：

```powershell
Copy-Item ".\samples\MarkKe.Sample.Crm\bin\Release\net10.0\MarkKe.Sample.Crm.dll" "C:\Program Files\MarkKe\Extensions\"
```

```powershell
Restart-Service MarkKeAdmin
```

啟動後會自動建立 `crm_customer` 資料表與選單。沒有出現的話，到「`GET /system/extension/list`」（平台管理員）看載入狀態與錯誤原因，或查看啟動記錄。

此時後端已經完成，可以直接用 Swagger 或 API 工具測試 `/crm/customer/list`。

## 步驟 7：前端頁面

頁面放 `ui/src/views/custom/crm/customer/index.vue`，API 呼叫放 `ui/src/api/custom/crm.js`。這兩個檔案在原始碼裡已經有，是依照核心「職位管理」頁面的寫法改的，可以直接照著改成你的欄位。

要點：
- 路徑對應：選單的 `Component`（`custom/crm/customer/index`）＝ `views/` 底下的相對路徑，不含 `.vue`。
- 按鈕用 `v-hasPermi="['crm:customer:add']"`，沒有該權限的人看不到。
- 表格分頁用共用的 `<pagination>` 元件；日期用 `parseTime`。

建置前端並部署：

```powershell
cd ui
npm install
npm run build
```

把 `ui/dist` 的內容覆蓋到伺服器的 `wwwroot`（安裝版是 `C:\Program Files\MarkKe\wwwroot`），瀏覽器重新整理。也可以重新跑 `scripts/build-installer.ps1` 做新的安裝包，一次包含後端與前端。

> 開發時不必每次都建置：在 `ui/` 執行 `npm run dev`（連接埠 80），改了頁面會立即更新；後端位址預設 `http://localhost:5297`，可用環境變數 `VITE_PROXY_TARGET` 改指向別的後端。

## 步驟 8：驗證

1. 用 `admin` 登入，左側應出現「客戶管理 > 客戶列表」。
2. 新增、修改、刪除客戶；名稱重複、名稱空白時會顯示錯誤訊息。
3. 到「操作日誌」，應看到「客戶管理」的新增、修改、刪除紀錄。
4. 多租戶：建立另一個租戶，用該租戶的管理員登入，客戶列表是空的，看不到平台的客戶；兩邊可以有同名客戶。

這幾點都有自動測試（`CrmSampleTests`）。

## 常見問題

**選單出現了，但打開是空白／404**
`Component` 路徑和前端檔案位置對不上，或前端還沒重新建置。路徑相對於 `ui/src/views/`，不含 `.vue`。

**呼叫 API 回 403**
登入者沒有該權限字串。超級管理員一定有；其他角色要在「角色管理」勾選對應的選單與按鈕。

**呼叫 API 回 404**
模組沒有載入。看 `GET /system/extension/list` 或啟動記錄；常見原因是 `.dll` 放錯資料夾、建置目標不是 `net10.0`、類別沒有實作 `IMarkKeExtension` 或沒有無參數建構式。

**模組載入失敗：找不到某個組件**
模組用到第三方套件時，把那些 `.dll` 放在同一個子資料夾，例如 `Extensions\Crm\Crm.dll` 加上它的相依；不要和主程式已有的套件版本衝突。

**我想多加一個欄位**
`EnsureCreatedAsync` 每次啟動都會把資料庫「補齊」到與你目前的實體模型一致：**缺少的資料表會建立、既有資料表缺少的欄位會新增**（新增的必填欄位用型別預設值填入既有資料列），所以新版本多了欄位或資料表，只要照常升級模組、重啟即可，不必自己寫 `ALTER TABLE`。它**只做新增**：不會刪除、改名或改欄位型別，也不會替既有資料表補索引——這些有資料風險，仍需自己在 `InitializeAsync` 寫升級語句（先檢查再執行，並且要能重複執行）。

**用的是 MySQL／SQL Server／PostgreSQL**
`UseMarkKeDatabase` 會跟著設定的資料庫走，建表與加欄位的語法由 EF 依資料庫產生。但目前只在 SQLite 實測過（有自動測試）；MySQL、SQL Server、PostgreSQL 請先在測試環境驗證。

**核心升級後我的模組壞了**
核心的公開介面（`MarkKe.Common`／`Data`／`Framework`）有變動時，模組要用新版重新建置。升級前先在測試環境跑一次。

## 下一步

- 把 `MarkKe.Sample.Crm` 複製一份改名，換成你自己的資料與邏輯。
- 需要排程？排程是核心的功能，可在「排程任務」頁指定呼叫你模組裡註冊的服務方法。
- 更多規則與限制請看 [extensions.md](extensions.md)。
