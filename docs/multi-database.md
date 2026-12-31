# 租戶模式與專屬資料庫

## 三種模式

| 模式 | 設定 | 適合 |
|---|---|---|
| 單一租戶、單一資料庫 | `Tenant:Enabled=false` | 只有一家公司使用。登入頁沒有租戶欄位，沒有租戶管理 |
| 多租戶、共用資料庫（預設） | `Tenant:Enabled=true` | 多家公司、規模不大、要最簡單的維運。資料以 `tenant_id` 區隔 |
| 多租戶、專屬資料庫 | `Tenant:Enabled=true` 且 `Tenant:DedicatedDatabase=true` | 要風險隔離：某家的資料量、異動或問題不影響其他家；可各自備份、還原、搬移 |

安裝程式有「租戶模式」頁（靜默安裝用 `/TENANT=single|shared|isolated`），也可以直接改設定檔 `appsettings.Local.json`。

專屬資料庫模式**不是全有或全無**：建立租戶時可以選「共用主資料庫」或「專屬資料庫」，兩種租戶並存。預設租戶（平台本身）永遠在主資料庫。

## 設定

```json
"Tenant": {
  "Enabled": true,
  "DedicatedDatabase": true,
  "DatabaseTemplate": "Server=db01;Port=3306;Database=markke_{code};Uid=markke;Pwd=xxxx;CharSet=utf8mb4;",
  "UpgradeOnStartup": true
}
```

- `DatabaseTemplate`：建立租戶時連線字串留空就用它，`{code}` 換成租戶代碼（連字號會變底線，例如 `acme-tw` → `acme_tw`）。範本裡的資料庫帳號需要有**建立資料庫**的權限；資料庫已存在則直接使用。
- 專屬資料庫與主資料庫必須是**同一種資料庫**（`Database:Provider`）。可以在不同的伺服器。
- `UpgradeOnStartup`（預設 true）：啟動時替每個專屬資料庫補上新版新增的資料表與欄位。

## 資料放在哪裡

| 資料 | 主資料庫 | 租戶專屬資料庫 |
|---|---|---|
| 租戶清單（`sys_tenant`，含連線字串） | ✅ 一律 | — |
| 平台管理員、平台的部門／角色／使用者 | ✅ | — |
| 租戶的部門、角色、使用者、日誌、登入原則 | （共用租戶）✅ | ✅ |
| 簽核、通知、自訂表單與資料、附件記錄、部落格 | （共用租戶）✅ | ✅ |
| 選單、字典、參數 | ✅ | ✅ 各自一份（建立時複製，之後各自升級） |
| 排程工作（Quartz）與其日誌 | ✅ 一律由平台管理 | — |

登入時先用租戶代碼到主資料庫找出租戶與它的資料庫，再到該資料庫驗證帳號密碼。

## 建立與升級

- 建立：租戶管理 → 新增 → 資料庫選「專屬資料庫」，連線字串可留空（用範本）。系統會建立資料庫（若不存在）、資料表、選單／字典／參數，再建立租戶管理員。任何一步失敗，租戶不會留下半成品。
- 升級：新版程式啟動時，自動對每個專屬資料庫補表補欄位（只新增，不改既有的）；某個租戶失敗只記錄在日誌，租戶列表會顯示「專屬（異常）」，網站與其他租戶照常運作。修好原因後按該列的「升級資料庫」重試。
- 刪除：租戶必須先停用。刪除會清除租戶資料並移除連線設定，但**不會 DROP 資料庫**——資料庫的去留由管理者決定。

## 限制與注意

- 連線字串**以明文存放在主資料庫**（`sys_tenant.db_connection`），API 與畫面只回傳遮蔽密碼後的版本。請限制主資料庫的存取，並替每個租戶使用權限最小的專屬帳號。
- 連線池：每個租戶資料庫各有自己的連線池。租戶很多時，注意資料庫伺服器的最大連線數（MySQL `max_connections`），必要時在連線字串設 `Maximum Pool Size`／`Max Pool Size`。
- 把既有的共用租戶**搬到**專屬資料庫（或相反）目前沒有工具，要自行匯出匯入。
- 平台管理員「進入」租戶時看到的是該租戶資料庫的資料；排程工作、租戶管理仍然在主資料庫。
- 自訂 `ITenantContext`（不使用內建 `TenantContext`）時，內建的建立租戶／升級無法使用。
- 擴充模組自己的 `DbContext` 要註冊成 `AddDbContext<T>((sp, o) => o.UseMarkKeDatabase(sp, configuration))`，並提供 `public long CurrentTenantId`，才會跟著租戶連到專屬資料庫（內建模組都已如此）。
- 擴充模組的背景工作若要處理所有租戶，要逐一涵蓋專屬資料庫：用 `TenantConnectionRouter.DedicatedTenantIds`，參考 `OverdueService`。

## 驗證

- SQLite（每個租戶一個檔案）與 MariaDB（真實 `CREATE DATABASE`）都有自動測試：`DedicatedDatabaseTests`。
- SQL Server、PostgreSQL 的建立資料庫語法已寫好，尚未在真實伺服器驗證。
