# 檔案儲存（共用）

核心內建的業務附件儲存層，供自訂表單的「附件」欄位使用，其他擴充模組也能注入使用。檔案**不公開**：下載一定要登入並符合該單據的權限。

## 設定：放在哪裡

選單「檔案儲存 → 儲存設定」（權限 `storage:config:list/edit`），**每個租戶各自一份**：

| 位置 | 說明 |
|---|---|
| 本機／網路路徑 | 資料夾留空 = 網站目錄下的 `uploads`（可用 `Upload:Root` 設定改預設）。要放到 **File Server**，直接填網路路徑，例如 `\\fileserver\markke`。 |
| FTP | 主機、連接埠、帳號、密碼、根資料夾，可選 FTPS。 |
| Cloudflare R2 | 帳號 ID、Access Key ID、Secret、Bucket（S3 相容簽章 v4）。 |

另有「單檔大小上限」。按「測試連線」會用畫面上的設定實際寫入、讀回、刪除一個小檔；**請務必在正式使用前測試**。

### 放到 File Server（網路路徑）注意

- 網站執行的帳號必須對該分享資料夾有讀寫權限。以 **Windows 服務**執行時，服務預設的本機系統帳號沒有網路權限，要到服務內容把「登入身分」改成有權限的網域或具名帳號。
- IIS 模式要把應用程式集區的身分設成有權限的帳號。
- 路徑不存在或沒權限時，上傳會回報「無法寫入檔案資料夾」。

### 目錄結構

`attach/t{租戶編號}/{範圍}/{年月}/{隨機名稱}{副檔名}`，例如 `attach/t1/dyn_order/202612/3f2a….pdf`。實際檔名存在資料庫（`file_object`），磁碟上是隨機名稱，不會因同名而覆蓋。

## 安全

- 一律不允許上傳執行檔與腳本：`.exe .bat .cmd .com .msi .ps1 .vbs .js .dll .sh .jar .html .htm .svg .php .aspx` 等。
- 附件欄位可再限制副檔名、檔案數與單檔大小。
- 下載回應帶 `X-Content-Type-Options: nosniff` 並以附件方式下載。
- 設定裡的 FTP 密碼、R2 Secret 存在資料庫、API 回傳時以 `******` 遮蔽；請限制資料庫的存取。

## 生命週期

1. 上傳（`POST /storage/upload?scope=dyn:表單代碼`）：檔案先存成「暫存」，回傳檔案編號。
2. 存資料時帶上檔案編號：檔案才綁定到該筆資料；超過一天沒綁定的暫存檔會被清掉。
3. 換檔、刪除資料：舊檔實體與記錄一併刪除；刪除租戶：該租戶所有檔案一併刪除。
4. 若中途換了儲存位置，舊檔仍在原位置（不會誤刪），要下載舊檔得暫時改回原設定。

## 給開發人員

```csharp
// 注入 StorageService（範圍字串自訂，例如 "myapp:contracts"）
var f = await storage.UploadAsync(stream, length, "合約.pdf", "application/pdf", "myapp:contracts", user);
await storage.BindAsync([f.FileId], "myapp:contracts", refId: 123, field: "file");
using var s = await storage.OpenAsync(f);
await storage.DeleteAsync([f.FileId]);
```

誰能上傳、誰能讀某個範圍，由你的模組實作 `IFileAccessPolicy`（`ScopePrefix` 是範圍前綴）並註冊成服務；沒有任何政策負責的範圍，上傳會被拒絕。

自訂表單的附件欄位政策：上傳需要該表單的新增或修改權限（或是這張表單簽核單的待辦人）；下載需要查詢權限，或是該單據的起單人、簽核人。

## 限制

- 檔案經由網站伺服器轉送（上傳與下載都先進記憶體），單檔上限預設 50 MB、最高 500 MB；很大的檔案請評估伺服器記憶體。
- 部落格模組仍使用它自己的公開檔案儲存（用於文章圖片），尚未合併。
- FTP 與 R2 尚未在真實伺服器驗證（寫入、讀回、刪除的程式已有，本機路徑有自動化測試）。
