# 在 MySQL / SQL Server / PostgreSQL 上驗證

專案預設使用 SQLite，整套測試（約 140 項）都在 SQLite 上跑過。其他三種資料庫的建表、升級與查詢語法已寫好，但**需要你在有該資料庫的環境裡跑一次才算驗證過**。這份文件說明怎麼跑，以及跑完怎麼判讀。

## 它驗證什麼

同一套測試改指向真實的資料庫伺服器，涵蓋：

- 全新資料庫由 EF Core 建表、種子資料（含 SQL Server 的 `IDENTITY_INSERT`、PostgreSQL 的序列對齊）。
- **既有資料庫升級**：模擬舊結構（拿掉 `tenant_id` 欄位、索引、`sys_tenant`），再跑升級流程，確認 `ALTER TABLE`、`CREATE INDEX`、建立 `sys_tenant` 在各資料庫的語法都可用。這是最需要真實資料庫驗證的部分。
- 多租戶隔離、租戶管理、進入租戶、排程工作的執行租戶、帳號、CRUD、程式碼產生器等全部 API 測試。
- 冒煙測試：中文／表情符號／長文字往返、時間不差時區、租戶代碼唯一索引、自動遞增編號不撞預設租戶。

## 準備

1. 一個**空的測試資料庫伺服器**（不要用正式環境）。
2. 一個有「建立／刪除資料庫」權限的帳號。測試會建立 `markke_t_xxxxxxxx` 的資料庫，測完自動刪除。
3. 把連線字串寫成範本，資料庫名稱的位置寫 `{db}`：

| 資料庫 | 連線字串範本 |
|---|---|
| MySQL / MariaDB | `Server=localhost;Port=3306;User=root;Password=xxx;Database={db}` |
| SQL Server | `Server=localhost,1433;User Id=sa;Password=xxx;TrustServerCertificate=True;Database={db}` |
| PostgreSQL | `Host=localhost;Port=5432;Username=postgres;Password=xxx;Database={db}` |

### 沒有現成資料庫時（不需要 Docker）

用 winget 安裝原生版本即可（會佔用本機資源，驗證完可解除安裝）：

```powershell
winget install Oracle.MySQL
winget install PostgreSQL.PostgreSQL.17
winget install Microsoft.SQLServer.2022.Developer
```

也可以用雲端的免費／試用資料庫，連線時要加 `-AllowRemote`（見下）。有 Docker 的人也可以用容器，例如：

```powershell
docker run -d --name mk-pg -e POSTGRES_PASSWORD=secret -p 5432:5432 postgres:17
docker run -d --name mk-mysql -e MYSQL_ROOT_PASSWORD=secret -p 3306:3306 mysql:8.4
docker run -d --name mk-mssql -e ACCEPT_EULA=Y -e MSSQL_SA_PASSWORD='Str0ng!Passw0rd' -p 1433:1433 mcr.microsoft.com/mssql/server:2022-latest
```

## 執行

先確認連線與權限（數秒）：

```powershell
powershell -ExecutionPolicy Bypass -File ./scripts/verify-databases.ps1 -Provider postgresql -Connection "Host=localhost;Port=5432;Username=postgres;Password=secret;Database={db}" -SmokeOnly
```

通過後跑完整測試（數分鐘）：

```powershell
powershell -ExecutionPolicy Bypass -File ./scripts/verify-databases.ps1 -Provider postgresql -Connection "Host=localhost;Port=5432;Username=postgres;Password=secret;Database={db}"
```

一次驗證多個：先設環境變數，再不帶參數執行，只會跑有設定的。

```powershell
$env:MARKKE_TEST_MYSQL      = "Server=localhost;Port=3306;User=root;Password=secret;Database={db}"
$env:MARKKE_TEST_POSTGRESQL = "Host=localhost;Port=5432;Username=postgres;Password=secret;Database={db}"
powershell -ExecutionPolicy Bypass -File ./scripts/verify-databases.ps1
```

> 指令前面的 `powershell -ExecutionPolicy Bypass -File` 只對這一次執行放行腳本，不會更改系統的執行原則；如果你的電腦允許執行腳本，直接 `./scripts/verify-databases.ps1` 也可以。

腳本的保護：

- **連線預檢**：一開始先確認伺服器的埠連得上（4 秒逾時）。連不上就立刻停止並指出主機與埠，不會建置也不會跑測試。SQL Server 具名執行個體（`host\name`）的埠是動態的，無法預檢，會略過這一步。
- 預設只允許連到**本機**，避免誤打到正式環境；確定是測試伺服器才加 `-AllowRemote`。
- 每個資料庫先跑冒煙測試，失敗就跳過完整測試，不必等整套逐一逾時。
- 冒煙測試會確認「實際使用的提供者」與你指定的一致，不會出現以為在測 MySQL、其實跑在 SQLite 的情況。

不想用腳本，也可以直接用環境變數跑：

```powershell
$env:MARKKE_TEST_PROVIDER = "mysql"
$env:MARKKE_TEST_CONNECTION = "Server=localhost;Port=3306;User=root;Password=secret;Database={db}"
dotnet test MarkKe.slnx
```

## 判讀結果

- **全部通過**：該資料庫的建表、升級與主要功能可用，可以把 README 的「僅 SQLite 實際測試過」改成實際驗證過的資料庫與版本。
- **有失敗**：把腳本最後列出的失敗測試名稱與錯誤訊息貼給我，多半是某個資料庫的 SQL 方言差異（引號、型別、索引語法、大小寫、字元集），可以針對性修正。
- 測試被中斷時，伺服器上可能殘留 `markke_t_` 開頭的資料庫，手動刪除即可。
- 腳本會先做連線預檢，連不上幾秒內就報錯；直接用 `dotnet test` 跑時沒有預檢，連不上的話單一測試可能要等近 50 秒才逾時。

## 尚未涵蓋

- 效能、大量資料與並行寫入。
- 各資料庫的特定版本差異（請在回報時註明版本）。
- 實際部署用的連線字串、備份與維運。


## 驗證結果紀錄

### MariaDB（本機，2026-12）
全部測試通過。起初程式碼產生器相關測試（約 19 項）在非 SQLite 上略過，因為產生器只有 SQLite 能用 SQL 建表、讀取實際資料表結構；之後產生器補上 MySQL／SQL Server／PostgreSQL 讀 `information_schema` 與建表，MariaDB 上產生器 37 項測試全數通過（SQL Server、PostgreSQL 尚未實測）。驗證中修掉的問題：驗證中修掉的問題：

- 流水號多人同時取號在 MySQL 發生死結：MySQL 改用單一 `INSERT … ON DUPLICATE KEY UPDATE` 取號。
- 部落格文章剛發布一秒內看不到：LINQ 裡直接寫 `DateTime.UtcNow` 會被翻成 `UTC_TIMESTAMP()`（只到秒）。寫查詢時請先把時間存成變數再比較。
- 小數欄位在 MySQL 讀回帶固定小數位（`20000.00`），規則訊息的 `{{欄位}}` 現在統一去掉多餘的 0。
