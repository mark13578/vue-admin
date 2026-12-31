# 伺服器安裝程式

把後端（自包含）與前端打包成單一 `MarkKe-Setup-<版本>.exe`。**目標電腦不需要安裝 .NET、Node.js 或任何執行環境。**

## 建置

需要 .NET SDK、Node.js、[Inno Setup 6](https://jrsoftware.org/isinfo.php)（`winget install JRSoftware.InnoSetup`）。只有建置的電腦需要，目標電腦都不需要。

```powershell
powershell -ExecutionPolicy Bypass -File scripts\build-installer.ps1 -Version 1.0.0
```

輸出在 `installer\output\MarkKe-Setup-1.0.0.exe`（約 50 MB）。前端沒有變動時加 `-SkipUi` 可略過 npm 建置。

## 安裝時選擇

| 部署方式 | 做了什麼 | 動到系統的範圍 |
|---|---|---|
| **獨立執行** | 只複製檔案；開始功能表有「啟動 MarkKe」，手動啟動、關視窗即停止 | 最小：沒有服務、沒有防火牆規則（除非勾選） |
| **Windows 服務**（預設） | 註冊服務 `MarkKeAdmin`（開機自動啟動、異常結束自動重啟） | 一個服務；防火牆規則可選 |
| **IIS 網站** | 建立應用程式集區與網站 `MarkKe`（OutOfProcess） | 一個 IIS 網站與集區；**不會**替您安裝 IIS 或 Hosting Bundle，缺少時在安裝畫面就會擋下並說明 |

三種方式都使用同一份自包含發行檔。IIS 模式仍需要 **ASP.NET Core Module**（隨 Hosting Bundle 安裝）；這是 IIS 的外掛，不是 .NET 執行環境。

### 連接埠與憑證

- **HTTP 連接埠** 留空 = **80**；**HTTPS 連接埠** 留空 = **443**，但只有提供 `.pfx` 憑證才會啟用 HTTPS。
- 安裝時會檢查連接埠有沒有被佔用（顯示是哪個程式），升級時自己先前佔用的不算衝突。
- IIS 模式的連接埠由網站繫結決定；憑證請在 IIS 管理員設定。
- 前端與 API 在**同一個連接埠**：網頁在 `/`，API 在 `/prod-api/`，健康檢查在 `/health`、API 文件在 `/swagger-ui/`。

### 網站標題與快取

「網站與快取」頁可設定網站標題（預設「小柯後台框架」，寫入 `appsettings.Local.json` 的 `Site:Title`，之後直接改設定檔再重啟即可），以及快取：**記憶體**（預設）或 **Redis**。單一台伺服器用記憶體就好，不需要 Redis；只有同時跑多台伺服器時才需要，且各台要共用同一個 `Jwt:Secret` 與上傳資料夾。安裝程式只連既有的 Redis，不會替您安裝。

### 租戶模式

安裝時選「單一租戶」「多租戶共用資料庫」或「多租戶各租戶專屬資料庫」，寫入設定檔的 `Tenant` 區段。三種模式的差異、限制與維運見 [multi-database.md](multi-database.md)。專屬資料庫模式下，連線字串範本由主資料庫的連線字串推導（資料庫名稱加上 `_{code}`；SQLite 則是資料資料夾下 `data\tenants\{code}.db`）。

### 資料庫

安裝畫面可選 **SQLite（預設，內建、不需另外安裝）／MySQL（MariaDB）／SQL Server／PostgreSQL**。選非 SQLite 時填伺服器位址、連接埠（自動帶入該資料庫的預設值）、資料庫名稱、帳號與密碼，安裝程式會組好連線字串寫進 `appsettings.Local.json`。

- 按「下一步」時會測試伺服器的連接埠連不連得上（只確認網路可達，不驗證帳密；帳密錯誤會在安裝最後的健康檢查看到，並指向記錄檔）。
- 資料庫伺服器要自備並已啟動；第一次啟動會自動建表並匯入初始資料，所以帳號需要有建立資料表的權限。
- SQL Server 帳號留空 = Windows 整合驗證（服務模式以 SYSTEM 執行，通常沒有權限，建議用 SQL 帳號）；具名執行個體主機填 `主機\執行個體`。
- 升級時預設帶入上次的選擇，**密碼留空表示沿用**現有密碼。切回 SQLite 不會刪除舊資料庫的資料。
- 位址、名稱、帳號、密碼不能含分號（`;`）；有需要請安裝後直接編輯 `appsettings.Local.json`。
- Redis 快取、多執行個體等進階設定仍然是編輯 `appsettings.Local.json`。

### 資料放哪裡

| 位置 | 內容 | 升級／解除安裝 |
|---|---|---|
| `C:\Program Files\MarkKe`（可自選） | 程式、`appsettings.Local.json` | 升級覆蓋程式，**保留** `appsettings.Local.json` |
| `C:\ProgramData\MarkKe` | `data\markke.db`、`uploads\`、`backups\`、`logs\setup.log` | 升級與解除安裝時**保留**（解除安裝可選擇一併刪除） |

預設用 SQLite 與記憶體快取，單機即可運作。改用 MySQL／SQL Server／PostgreSQL 或 Redis：編輯 `appsettings.Local.json`（寫法同 README「設定」），然後重新啟動服務／網站。**這個檔案升級時不會被覆蓋**；安裝程式只會補上缺少的預設值與更新連接埠，不會動您改過的內容。

首次安裝會產生這台伺服器專屬的 `Jwt:Secret`，升級時保留（使用者不會被登出）。預設帳號 `admin` / `admin123`、租戶代碼 `default`，**登入後請立即修改密碼**。

## 升級

直接執行新版安裝程式（會預設為上次的選擇）。流程：停止服務／網站 → **備份資料庫**到 `ProgramData\MarkKe\backups`（保留最近 10 份）→ 覆蓋程式 → 啟動。新版啟動時會自動升級資料庫結構，所以備份很重要。

## 靜默安裝（批次部署）

以系統管理員身分執行：

```powershell
.\MarkKe-Setup-1.0.0.exe /VERYSILENT /SUPPRESSMSGBOXES /MODE=service /PORT=8080
.\MarkKe-Setup-1.0.0.exe /VERYSILENT /MODE=service /PORT=80 /HTTPSPORT=443 /CERT=C:\certs\site.pfx /CERTPASS=xxxx /TASKS=firewall
.\MarkKe-Setup-1.0.0.exe /VERYSILENT /MODE=iis /PORT=8081
.\unins000.exe /VERYSILENT /DELETEDATA=1      # 解除安裝並刪除資料；不加 /DELETEDATA 則保留
```

```powershell
.\MarkKe-Setup-1.0.1.exe /VERYSILENT /MODE=service /PORT=80 /DBPROVIDER=MySql /DBHOST=db01 /DBPORT=3306 /DBNAME=markke /DBUSER=markke /DBPASS=xxxx
```

網站與快取參數：`/TITLE="公司後台"`（網站標題）、`/CACHE`（`Memory` 或 `Redis`）、`/REDISHOST`、`/REDISPORT`、`/REDISPASS`（升級留空沿用）。

租戶模式參數：`/TENANT`（`single` 單一租戶、`shared` 多租戶共用資料庫〔預設〕、`isolated` 各租戶專屬資料庫）。說明見 [multi-database.md](multi-database.md)。

資料庫參數：`/DBPROVIDER`（`Sqlite`、`MySql`、`SqlServer`、`PostgreSql`）、`/DBHOST`、`/DBPORT`、`/DBNAME`、`/DBUSER`、`/DBPASS`。

`/MODE` 為 `standalone`、`service`、`iis`；`/DIR="D:\MarkKe"` 可指定安裝位置；`/TASKS=firewall` 開放防火牆。

## 疑難排解

- 記錄：`C:\ProgramData\MarkKe\logs\setup.log`（安裝與設定過程）。服務模式的執行期錯誤在「事件檢視器 > Windows 記錄 > 應用程式」。
- 安裝完成但提示 60 秒內沒有回應：多半是資料庫連線設定有誤（檢查 `appsettings.Local.json`），或連接埠被防火牆擋住。
- IIS 模式 500.19 / 502.5：確認已安裝 Hosting Bundle，且集區帳號對資料資料夾有寫入權限（安裝程式已設定）。

## 之後加入 FQDN 與授權檔

這份安裝程式為此預留了位置，只要改 `installer\MarkKe.iss`，不必動發行流程：

- **授權檔**：在 `[Setup]` 加 `LicenseFile=` 即出現授權合約頁；授權金鑰檔則用 `[Files]` 複製到 `ProgramData\MarkKe`，並由後端讀取。
- **FQDN**：在連接埠頁加一欄，寫入 `Kestrel` 憑證與（IIS 模式）網站繫結的主機名稱（`/bindings:https/*:443:fqdn`）。

## 這一版沒有做的事

- 沒有替目標電腦安裝 IIS 或 Hosting Bundle（刻意不碰系統功能，缺少時明確提示）。
- 沒有自動申請憑證；HTTPS 需要自備 `.pfx`。
- 沒有數位簽章：Windows SmartScreen 會顯示「未知的發行者」。有程式碼簽章憑證後，在 `[Setup]` 設定 `SignTool` 即可。
- IIS 模式尚未在真實環境驗證（服務模式已實機驗證），見 CHANGELOG。
