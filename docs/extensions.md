# 擴充模組（掛上客製程式）

> 想要一步一步照著做一個完整的模組（資料表、增刪改查、選單權限、前端頁面）？請看 [教學：客戶管理](extensions-tutorial.md)。

MarkKe 是公版。客製功能**不要改核心程式**，做成獨立的擴充模組：一個 `.dll`，放進伺服器的 `Extensions` 資料夾，重新啟動就自動載入。核心升級時，您的模組不會被覆蓋，也不需要合併程式碼。

```
MarkKe 安裝資料夾
├─ MarkKe.Admin.exe
├─ wwwroot\            ← 前端（建置後的檔案）
└─ Extensions\
   ├─ MyCrm.dll        ← 直接放 .dll
   └─ Billing\         ← 或放子資料夾：Billing\Billing.dll，相依的 .dll 放在同一個子資料夾
```

## 後端：做一個模組

範例專案在 [`samples/MarkKe.Sample.Extension`](../samples/MarkKe.Sample.Extension)，複製它當起點。

1. 建立類別庫專案（`net10.0`），加入 `<FrameworkReference Include="Microsoft.AspNetCore.App" />`，並引用 `MarkKe.Common`、`MarkKe.Data`、`MarkKe.Framework`（專案參考加上 `<Private>false</Private>`，執行時由主程式提供，不要把它們複製進模組資料夾）。
2. 寫一個實作 `IMarkKeExtension` 的公開類別（需要無參數建構式）：

```csharp
public class MyCrmExtension : IMarkKeExtension
{
    public string Name => "客戶管理";

    public void ConfigureServices(IServiceCollection services, IConfiguration configuration)
        => services.AddScoped<CustomerService>();          // 註冊自己的服務

    public async Task InitializeAsync(IServiceProvider sp, CancellationToken ct)
    {
        var db = sp.GetRequiredService<MarkKeDbContext>();
        // 建自己的資料表（見下）、補選單：
        await ExtensionMenus.EnsureAsync(db, parentMenuId: 0, [ /* 選單節點 */ ], ct);
    }
}
```

3. Controller 照一般 ASP.NET Core 寫，**不需要註冊**，模組載入時會自動加入路由。權限用 `[RequirePermission("crm:customer:list")]`，登入使用者用 `HttpContext.Items["LoginUser"]`，回傳用 `AjaxResult`，與核心的寫法一致。
4. 建置後把 `.dll` 複製到 `Extensions` 資料夾，重新啟動伺服器。

### 選單與權限
`ExtensionMenus.EnsureAsync` 補選單，可重複執行，已存在的不會被覆寫（管理員改過的名稱、排序都會保留）。新選單會自動授權給各租戶的「租戶管理員」角色；超級管理員本來就看得到全部。權限字串請用自己的前綴（如 `crm:`）。以 `system:tenant:`、`system:menu:`、`system:dict:`、`system:config:`、`monitor:`、`tool:` 開頭的是平台專用，其他租戶拿不到。

### 資料表
- 模組自己的資料表，在 `InitializeAsync` 裡用 `db.Database.ExecuteSqlRawAsync("CREATE TABLE IF NOT EXISTS ...")` 建立；要同時支援多種資料庫時依 `db.Database.ProviderName` 分支。
- 要依租戶隔離資料，資料表加 `tenant_id` 欄位，查詢時用 `MarkKeDbContext.CurrentTenantId` 過濾。刪除租戶時要一併清掉你的資料，註冊 `ITenantDataCleaner`（見 [notify.md](notify.md) 的做法）。
- 要發通知（Email／LINE／微信／站內信），注入 `INotifier`，用法見 [notify.md](notify.md)。
- 也可以在模組裡自己定義 `DbContext`，使用同一組連線字串（`configuration.GetConnectionString("Default")`）。

### 設定
模組的設定放進 `appsettings.Local.json`（升級不會被覆蓋），在 `ConfigureServices` 用傳入的 `IConfiguration` 讀取，例如 `Crm:ApiKey`。

### 載入規則
- 資料夾預設是程式所在資料夾下的 `Extensions`，可用 `Extensions:Path` 改位置；`Extensions:Enabled=false` 整個停用。
- 模組載入或初始化失敗時，**只略過該模組**，其他模組與伺服器照常啟動；原因寫在啟動記錄，也可在 `GET /system/extension/list`（平台管理員）查到。
- 載入的是 `.dll` 本身；模組用到的第三方套件請放在同一個子資料夾。模組不能引用與主程式版本衝突的套件。
- 模組跟主程式一起升級：核心的公開介面（`MarkKe.Common`／`Data`／`Framework`）改版時，模組需要重新建置。

## 前端：客製頁面

前端是建置時才合併的（Vue + Vite），所以**新增頁面需要重新建置前端一次**，但不用改核心檔案：

1. 頁面放在 `ui/src/views/custom/<模組名>/`，API 呼叫放在 `ui/src/api/custom/`（範例：`views/custom/sample/index.vue`）。
2. 選單的「元件路徑」填 `custom/<模組名>/index`（後端 `ExtensionMenu.Component`），頁面會被自動找到。
3. `cd ui && npm run build`，把 `ui/dist` 放進伺服器的 `wwwroot`（或重新跑 `scripts/build-installer.ps1` 做新的安裝包）。

只改後端（新增 API、改邏輯）時**完全不需要重新建置前端**。

## 範例
`samples/MarkKe.Sample.Extension` 示範一個服務、一支 API（`GET /sample/hello`）、一個選單頁面。體驗方式：

```powershell
dotnet build samples/MarkKe.Sample.Extension -c Release
# 把 samples\MarkKe.Sample.Extension\bin\Release\net10.0\MarkKe.Sample.Extension.dll 複製到伺服器的 Extensions 資料夾，重新啟動
```

重新啟動後，登入會多一個「範例模組 > 打招呼」選單（前端要有 `views/custom/sample`，開發模式已包含）。

## 這一版沒有做的事
- 模組不能在不重新啟動的情況下載入／卸載（熱插拔）。
- 前端沒有「執行期載入」的機制；客製頁面需要重新建置前端。
- 模組之間沒有相依管理與載入順序控制（依檔名排序）。
