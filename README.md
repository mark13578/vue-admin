<p align="center"><img src="ui/src/assets/logo/logo.svg" alt="MarkKe logo" width="96"></p>

# MarkKe 小柯後台框架

小柯後台框架（MarkKe）：以 .NET 10 實作的後台管理框架，後端為 ASP.NET Core + EF Core，前端為 Vue3 + Element Plus（繁體中文）。

> 本專案的功能與前端移植自開源專案 [RuoYi-Vue](https://gitee.com/y_project/RuoYi-Vue)（MIT 授權），原始授權聲明保留於 [LICENSE](LICENSE)。

## 專案結構

| 路徑 | 說明 |
|---|---|
| `src/MarkKe.Admin` | 進入點、Controllers、設定檔 |
| `src/MarkKe.Common` | 共用常數與工具 |
| `src/MarkKe.Data` | EF Core `MarkKeDbContext`、實體、種子資料 |
| `src/MarkKe.Framework` | JWT 驗證、`[RequirePermission]`、`[Log]`、登入服務 |
| `src/MarkKe.System` | 系統管理服務（使用者、角色、選單、部門…） |
| `src/MarkKe.Quartz` | 排程工作 |
| `src/MarkKe.Generator` | 程式碼產生器（Scriban 範本） |
| `tests/MarkKe.Tests` | xUnit 整合測試（`WebApplicationFactory`） |
| `ui/` | Vue3 前端 |
| `ui/src/assets/logo/logo.svg` | Logo（藍色圓角底、白色 K、右上綠點；另有一份在 `ui/public/logo.svg` 作為分頁圖示） |

## 快速開始

需求：.NET 10 SDK、Node.js。

```powershell
# 後端（Development、SQLite，監聽 http://localhost:5297）
cd src\MarkKe.Admin
dotnet run --launch-profile http

# 前端（另一個終端機，http://localhost，/dev-api 代理到 5297）
cd ui
npm install
npm run dev
```

預設帳號 `admin`，密碼 `admin123`（請上線前修改）。

## 設定

`src/MarkKe.Admin/appsettings*.json`：

- `Database:Provider`：`Sqlite`（預設）、`MySql`、`SqlServer`、`PostgreSql`
- `ConnectionStrings:Default`：連線字串
- `Database:AutoMigrate` / `Database:AutoSeed`：啟動時自動建表／塞入預設資料（預設皆為 `true`）
- `Cache:Provider`：`Memory`（預設）或 `Redis`（連線字串在 `Cache:RedisConnection`；Production 設定檔預設用 Redis）
- `Tenant:Enabled`：是否啟用多租戶（預設 `true`，見下方「多租戶」）

首次啟動會自動建立資料表並塞入預設資料。想重置開發資料庫：停掉後端，刪除 `src/MarkKe.Admin/markke.db*`。

直接執行 DLL 時預設為 Production（MySQL），需自行設定：

```powershell
$env:ASPNETCORE_ENVIRONMENT="Development"
```

### 改用 Redis 快取

登入 token、驗證碼、字典與參數快取預設放在程序記憶體（重啟即清空、無法多台共用）。要改用 Redis：

1. 準備一台 Redis（例如 `docker run -d -p 6379:6379 redis:7`）。
2. 設定 `Cache:Provider` 為 `Redis`，並指定連線字串（含密碼時：`host:6379,password=xxx`）：

```powershell
$env:Cache__Provider="Redis"
$env:Cache__RedisConnection="localhost:6379"
```

   或直接改 `appsettings.json`（`Production` 設定檔預設已是 Redis）。
3. 重新啟動後端。啟動時會先對 Redis 做一次寫入／讀回／刪除測試；連不上就直接啟動失敗並顯示主機與埠（不含密碼），不會悄悄退回記憶體快取。
4. 「系統監控 → 快取監控」會顯示 Redis 的 INFO 與指令統計；改用記憶體快取時則顯示程序內的等價資訊。

注意：改用 Redis 後，既有的登入 token 會失效；多台部署時，`Jwt:Secret` 需設成相同的值。

環境變數可覆寫設定，例如 `Database__Provider=Sqlite`、`ConnectionStrings__Default="Data Source=x.db"`。

## 多租戶

採「共用資料庫、資料表加 `tenant_id`」。預設啟用（`Tenant:Enabled=true`）。所有資料屬於預設租戶（編號 1、代碼 `default`），不新增租戶就與單租戶沒有差別。不需要多租戶時，把 `Tenant:Enabled` 設為 `false`（或環境變數 `Tenant__Enabled=false`）：所有資料都使用預設租戶，登入頁也不會出現租戶欄位，租戶管理頁會提示「目前未啟用多租戶」。

**啟用時**：

- 登入、註冊頁多一個「租戶代碼」欄位，不分大小寫；留空代表預設租戶。
- 租戶不存在、已停用、已到期，登入都回同一句訊息（避免被用來探測有哪些租戶）。
- 租戶被停用或到期後，該租戶既有的登入也會失效（租戶資訊最多快取 1 分鐘）。

**哪些資料按租戶隔離**：部門、使用者、職位、角色、通知公告、操作日誌、登入紀錄。查詢由 EF Core 全域過濾自動加上 `tenant_id`；寫入自動填入目前租戶，寫入其他租戶的資料或把資料改到別的租戶會直接拒絕。線上使用者與強制登出也限定在自己的租戶。

**所有租戶共用**：選單、字典、系統參數、排程、程式碼產生器、租戶本身。

**既有資料庫**：啟動時自動補上 `sys_tenant` 資料表與各表的 `tenant_id` 欄位（含索引），既有資料全部歸入預設租戶，可重複執行。升級前建議先備份資料庫。

**與授權系統整合**：延伸專案只需實作並註冊下列介面（定義在 `MarkKe.Common/Abstractions/Tenancy.cs`）：

| 介面 | 用途 |
|---|---|
| `ITenantProvider` | 依租戶代碼／編號查詢租戶是否存在、啟用、到期。預設讀取 `sys_tenant`，可改為詢問授權系統 |
| `ITenantContext` | 目前請求的租戶。預設由登入與 JWT 決定，可改由授權系統的 claim 決定 |
| `IAuthProvider` | 外部身分驗證（原有介面） |

在 `AddMarkKeDatabase` / `AddMarkKeFramework` 之前註冊自己的實作即可取代預設。

**租戶管理頁**（「系統管理 → 租戶管理」，既有資料庫升級後啟動時自動補上選單，原本能看「伺服器監控」的角色一併授權）：

- **新增租戶**一次建好：租戶、以租戶命名的頂層部門、角色「租戶管理員」（資料範圍：全部），以及第一位管理員帳號（你填帳號與密碼）。整個流程在同一個交易內，失敗不會留下半套資料。新租戶的管理員用「租戶代碼 + 帳號 + 密碼」登入。
- 租戶代碼：2–32 個英文小寫、數字、`_`、`-`，以英數字開頭，建立後不可修改。
- **停用／啟用**：預設租戶不可停用。停用後該租戶已登入的人立即失效（管理動作會清掉租戶快取，不必等 1 分鐘）。
- **到期時間**：可留空（永不過期）；預設租戶不可設定。輸入與顯示都以**伺服器所在時區**為準，資料庫存 UTC。
- **重設密碼**：平台管理員可重設租戶內任一使用者的密碼。
- **刪除**：只能刪除已停用的租戶，並**永久刪除**它所有的使用者、角色、部門、職位、公告與日誌，無法復原；預設租戶不可刪除。
- 租戶管理只有預設租戶（平台）能操作；其他租戶即使被授權也會被拒絕（403）。若多租戶尚未啟用，頁面頂端會提示「建立的租戶暫時無法登入」。

**進入租戶（跨租戶管理）**：預設租戶的超級管理員（使用者編號 1）可在租戶列表按「進入」，之後看到、修改的都是該租戶的資料（使用者、部門、角色、公告…），頂端出現橘色「目前在：○○公司」標籤，點 × 離開。

- 只有平台的超級管理員可以進入；租戶管理員、其他租戶的人無法，也不受影響。需先啟用多租戶，且目標租戶必須啟用、未到期。
- 進入期間寫入的資料屬於該租戶，**操作日誌也記在該租戶裡**（操作人顯示 `admin`），租戶管理員看得到平台做了什麼。
- 進入期間該租戶被停用、到期或刪除，會自動回到平台，不會把管理員鎖在外面。
- 進入狀態跟著登入階段，登出或重新登入後回到平台。

**排程工作的執行租戶**：排程工作本身由平台統一管理，每個工作可指定「執行租戶」（啟用多租戶時，排程頁才會出現這個欄位；沒指定＝預設租戶）。工作執行時，所有資料查詢都限定在該租戶內，執行日誌會註明租戶。

- 多租戶啟用時，租戶已停用、到期或被刪除，工作不會執行，日誌記為失敗並說明原因。
- 租戶下還有排程工作時不能刪除租戶，請先刪除或改派工作；編輯工作時若沒帶租戶欄位，會維持原本的指定。
- 內建的示範任務都只寫日誌，不碰資料；新增的 `ryTask.ryTenantInfo` 會回報該租戶的使用者數，可用來確認工作確實在指定租戶下執行。自己寫的任務在工作內注入 `MarkKeDbContext` 即可，查詢會自動限定在該租戶。
- 工作的執行日誌（`sys_job_log`）仍是平台共用的一份。

**平台層級功能**：租戶管理、選單管理、字典管理、參數設定、排程工作、伺服器／快取／健康監控、系統工具（程式碼產生等）屬於整個系統共用，只有預設租戶能使用。非預設租戶的選單看不到這些項目，權限也會在伺服器端被拿掉——即使租戶管理員直接呼叫 API 把這些選單加進自己的角色，也不會生效。

**操作日誌不記錄密碼**：操作日誌的請求參數會把名稱含 `password`、`pwd`、`secret`、`token` 的欄位值遮成 `******`。（舊版曾把密碼明文寫進操作日誌；升級後請檢查 `sys_oper_log`，若有舊紀錄含密碼，請自行清除並更換相關密碼。）

**時間格式**：API 輸出的時間帶 `Z`（UTC），前端依瀏覽器時區轉成本地時間顯示。

**目前限制**：

- 使用者編號 1 是平台「超級管理員」（擁有全部權限），平時只看得到預設租戶的資料，要看別的租戶需「進入」；沒有同時看所有租戶資料的彙總視圖。其他租戶的管理員要靠角色授權。
- 僅 SQLite 實際測試過；MySQL、SQL Server、PostgreSQL 的升級與建表語法已寫好但尚未在真實資料庫驗證。同一套測試可指向這三種資料庫，驗證腳本與步驟見 [docs/verify-databases.md](docs/verify-databases.md)。

## 擴充模組（客製功能）

客製功能做成獨立 `.dll`，放進安裝資料夾的 `Extensions`，重新啟動即自動載入，不用改核心程式，也不會被升級覆蓋。前端客製頁面放 `ui/src/views/custom/`。範例與教學（做一個客戶管理模組）見 [docs/extensions-tutorial.md](docs/extensions-tutorial.md)，規則與參考見 [docs/extensions.md](docs/extensions.md)。

## 部落格（選用）

`extensions/MarkKe.Blog` 是選用的擴充模組：後台管理文章（Markdown 或富文本）、隨筆、分類、標籤、留言與留言板（含回覆、按讚）、友情連結與檔案，前台是免登入的公開頁面 `/blog/{租戶代碼}`，每個租戶各有一份。安裝方式、安全規則與限制見 [docs/blog.md](docs/blog.md)。

## 通知引擎

核心內建 Email、LINE、微信公眾號、站內信四個通道。開發人員注入 `INotifier` 一行就能發通知；管理者在「通知中心」自己設定範本，以及「什麼事件、誰、用哪個通道收到」。每個租戶各自設定通道金鑰。LINE／微信可由使用者用綁定碼自助綁定。用法、各通道設定與限制見 [docs/notify.md](docs/notify.md)。

## 簽核引擎（引擎階段）

核心內建簽核流程引擎：簽核人直接取自組織資料（部門主管、角色、職務），支援會簽、或簽、比例、並簽、條件分支、退回、轉交、加簽、逾時與通知事件。目前提供 API 與程式介面（`IWorkflowService`），管理畫面（簽核線精靈、bpmn.js）在下一階段。用法與限制見 [docs/workflow.md](docs/workflow.md)。

## 描述式引擎（自訂表單）

用設定描述資料表與增刪改查頁面：在後台設計欄位、發布後自動建立真實資料表與選單，通用頁面立即可用，不用編譯也不用重建前端。支援單表、主子表、樹表、綁定簽核流程，並可用「簡單規則」或 C# 鉤子（`IDynamicHook`）加入自訂邏輯。用法見 [docs/dynamic.md](docs/dynamic.md)。

## 登入原則

「系統管理 > 登入原則」以**租戶為單位**設定：驗證碼、自助註冊、登入失敗鎖定、密碼長度與複雜度、初始密碼、首次登入須改密碼、密碼有效天數。預設值與舊版行為相同（長度 5–20、不限字元、失敗 5 次鎖 10 分鐘、需要驗證碼、不開放註冊、初始密碼 `123456`）。須改密碼的使用者登入後只能使用個人中心，改完才解除。網站標題可在設定檔 `Site:Title` 設定。

## 伺服器安裝程式

可以打包成單一 `MarkKe-Setup.exe`：自包含（目標電腦不用裝 .NET），安裝時選 **獨立執行／Windows 服務／IIS**，連接埠可自訂（未填 HTTP 用 80、HTTPS 用 443）。建置、靜默安裝與升級方式見 [docs/installer.md](docs/installer.md)。

```powershell
powershell -ExecutionPolicy Bypass -File scripts\build-installer.ps1 -Version 1.0.0
```

## 測試

```powershell
dotnet test MarkKe.slnx
```

每個測試類別使用獨立的暫存 SQLite 資料庫，不會動到開發資料庫。要改用 MySQL、SQL Server 或 PostgreSQL 跑同一套測試，請看 [docs/verify-databases.md](docs/verify-databases.md)（`scripts/verify-databases.ps1`）。若後端正在執行，DLL 會被鎖住導致建置失敗，請先停止後端。

## 功能

- 使用者、角色、選單、部門、職位、字典、參數、公告、登入／操作日誌
- 系統監控：線上使用者、排程工作、快取、伺服器資訊
  - 伺服器監控分兩層：**系統層**（整台主機的 CPU、實體記憶體、磁碟；Windows 與 Linux 支援，其他平台顯示「不支援」）與**應用程式層**（本程序的 CPU、記憶體、GC、執行緒、控制代碼）
  - 長期趨勢、告警、請求延遲等不內建，建議交給 Prometheus／OpenTelemetry 之類的外部工具
- JWT 驗證、權限 `[RequirePermission]`、操作日誌 `[Log]`、資料權限
- 驗證碼（參數 `sys.account.captchaEnabled`）
- **註冊**：參數 `sys.account.registerUser` 設為 `true` 後，登入頁才出現「立即註冊」。預設關閉。
- **螢幕鎖定／解鎖**：`POST /unlockscreen`，連續輸入錯誤 5 次鎖定 10 分鐘（計數存在記憶體，重啟後歸零）
- **健康狀態頁**：「系統監控 → 健康狀態」顯示資料庫與快取的狀態、耗時，可手動檢查或每 10 秒自動更新；後端停止時會明確顯示「無法取得」並把舊資料淡化。既有資料庫升級後啟動時會自動補上這個選單（原本能看「伺服器監控」的角色一併授權）；不想顯示請在選單管理「停用」，不要刪除，否則下次啟動會再補回來。
- **健康檢查**：`GET /health`（免登入）檢查資料庫與快取，正常與降級都回 200，任一項失敗（異常）回 503，可給負載平衡器或監控系統使用。
  - **降級**：檢查成功但耗時超過門檻（預設 1000 毫秒，可用 `Health:DegradedThresholdMs` 調整，例如 `$env:Health__DegradedThresholdMs="500"`）。降級仍回 200，避免負載平衡器把「只是偏慢」的實例摘掉；要告警請監控回應內容的 `status`。
  - 失敗優先於降級：壞掉的項目標「異常」，不會被標成降級。回應只含狀態與概括描述，不含例外細節。
- Swagger：`http://localhost:5297/swagger-ui/index.html`

## 程式碼產生器

「系統工具 → 程式碼產生」：匯入資料表後可選三種範本。

| 範本 | 說明 |
|---|---|
| 單表（crud） | 6 個檔案：實體、Service、Controller、前端頁面、API、選單 SQL |
| 樹表（tree） | 需指定樹編碼、父編碼、名稱欄位 |
| 主子表（sub） | 7 個檔案，多一個子表實體；新增／修改在交易內處理，刪除會連帶刪除子表資料 |

產生後的檔案不會自動接上系統，需手動：

1. 在 `MarkKeDbContext` 加入 `DbSet<實體>`。
2. 註冊服務 `AddScoped<XxxService>()`（各 Service 檔案開頭註解有說明）。
3. 前端檔案放入 `ui/src`，執行選單 SQL 後頁面才會出現在側邊選單。

畫面上沒有建表按鈕，需自行建表後匯入，或呼叫 `POST /tool/gen/createTable?sql=<CREATE TABLE 語句>`（需登入）。

## 已知限制

- 註冊預設關閉；解鎖錯誤計數僅存記憶體。
- 主子表僅支援單一子表；樹表需符合欄位限制（產生時會驗證並提示）。
- 後端重啟後既有 token 會失效，需重新登入。
- `System.Security.Cryptography.Pkcs` 與 `Microsoft.OpenApi` 為了修補弱點在專案檔中釘住版本，上游升級後可移除。

## 前端繁體化

`ui/src` 已由簡體轉為繁體（OpenCC 臺灣用語 + 少量自訂詞），Element Plus 語系為 `zh-tw`。`ui/README.md`、`LICENSE`、`ui/html/ie.html` 未轉換。

## 版本控制

各次變更與升級注意事項見 [CHANGELOG.md](CHANGELOG.md)。

本專案使用 git，預設分支為 `main`，目前只在本機，未設定遠端。`.gitignore` 已排除不應提交的內容：

- 建置輸出：`bin/`、`obj/`、`TestResults/`、`ui/node_modules/`、`ui/dist/`
- 本機資料庫：`*.db`、`*.db-shm`、`*.db-wal`（內含帳號與密碼雜湊）
- 上傳檔案：`src/MarkKe.Admin/uploads/`

常用指令：

```powershell
git status
git log --oneline
git add -A
git commit -m "說明這次改了什麼"
```

要推送到遠端時：

```powershell
git remote add origin <你的倉庫網址>
git push -u origin main
```

> 推送前請先更換 `appsettings.json` 的 `Jwt:Secret`，以及 `appsettings.Production.json` 的資料庫範例密碼；正式環境建議改用環境變數。

## 授權

見 [LICENSE](LICENSE)。
