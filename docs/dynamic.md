# 描述式引擎（自訂表單）

用「設定」描述資料表與增刪改查頁面：在後台「自訂表單 → 表單設計」畫面設計欄位，發布後系統**自動建立真實資料表與選單**，通用頁面與 API 立即可用——**不用編譯、不用重建前端**。

## 一、快速上手

1. 「自訂表單 → 表單設計 → 新增表單」，填表單代碼（小寫英文開頭，例如 `order`）與名稱。
2. 「欄位」頁籤新增欄位：型別（文字、長文字、整數、小數、日期、日期時間、是／否、下拉）、必填、唯一、列表顯示、搜尋方式（包含／相等／區間）、可排序、預設值。
3. 按「檢查」看有沒有問題，再按「儲存並發布」。
4. 發布後：建立資料表 `dx_代碼`（非預設租戶為 `dx_t租戶編號_代碼`）、在「自訂表單」目錄下建立選單與按鈕權限（`dyn:代碼:list|add|edit|remove|export|import|submit|action`）。到「角色管理」把選單授權給角色（租戶管理員會自動取得）。重新整理頁面後選單出現。

## 二、表單種類

| 種類 | 說明 |
|---|---|
| 單表 | 一般資料表 |
| 主表 | 可掛多個明細表，新增／修改時主表與明細同一個交易儲存 |
| 明細表 | 選擇「所屬主表」；沒有自己的選單，在主表的對話框裡以表格編輯；修改主表時明細**整批取代**（沒帶 `details` 就不動） |
| 樹表 | 有上下層（`parent_id`），列表不分頁以樹狀顯示；擋下「掛到自己或自己的下層」，有下層不能刪 |

### 關聯欄位（字典、使用者、部門）

欄位型別除了八種基本型別，還有三種直接連到核心資料的：

| 型別 | 存什麼 | 頁面上 | 設定 |
|---|---|---|---|
| 字典 | 字典值（文字） | 下拉，選項來自「系統管理 → 字典管理」該類型的啟用項目 | 要選字典類型 |
| 使用者 | 使用者編號 | 可搜尋帳號或姓名的下拉 | — |
| 部門 | 部門編號 | 部門樹下拉 | — |

- 儲存時會檢查：字典值要在該類型裡、使用者與部門要存在（刪除的不算）。
- 列表與詳情的資料多一個 `欄位名__label`（字典標籤、使用者姓名、部門名稱），自訂程式與 API 讀資料時可直接用。
- 搜尋、排序照存的值；使用者欄位可當規則「發站內信」的通知對象。
- Excel：匯出是文字；匯入填字典標籤（或值）、使用者帳號（或姓名，重名要改填帳號）、部門名稱。
- 選項 API（登入即可用）：`GET /dyn/ref/dict/{類型}`、`GET /dyn/ref/user?keyword=`、`GET /dyn/ref/dept`。
- 不做外鍵約束；之後若字典項目或使用者被刪，頁面會顯示原值。

### 單號（客戶自訂編號規則）

欄位型別選「單號」，按「設定規則」。單號是給人看的編號；資料庫裡主子表的關聯一律用內碼（`id`、`master_id`、`parent_id`），所以單號規則改了不影響關聯。

規則由固定文字與代號組成：

| 代號 | 意思 | 例 |
|---|---|---|
| `{yyyy}` `{yy}` `{MM}` `{dd}` `{yyyyMM}` `{yyMMdd}`… | 日期（儲存當下，伺服器本地時間） | `202612` |
| `{0000}` | 流水號，幾個 0 補幾位；**必須且只能有一個** | `0007` |
| `{field:欄位名}` | 引用欄位的值，且**依這個值各自編號** | 部門 A、B 各自從 001 開始 |

流水號歸零時機：不歸零、每年、每月、每日。範例：`PO-{yyyyMM}-{0000}` → `PO-202612-0001`；`{field:dept}-{yyMM}{000}` → `A-2612001`。

- 新增時自動產生，**請求裡帶的單號會被忽略**，修改時不會換號、也不能改；欄位自動建唯一索引。
- 取號與儲存在同一個交易：儲存失敗，號碼一起回復；刪除資料不會讓號碼重複使用；多人同時儲存會排隊取號，不會撞號。
- 規則引用的欄位沒填時，儲存會失敗並提示。Excel 匯入時單號欄位由系統產生（範本沒有這一欄）。
- 明細表不支援單號。
- 綁定簽核時，簽核單的「單號」與標題會用這個單號（沒有單號欄位時顯示系統內碼）。

### 選單位置

設計器的「選單位置」可選要把這張表單的選單掛在哪個目錄下（預設是「自訂表單」目錄）。可選的目錄來自「系統管理 → 選單管理」，想要新的分類（例如「人事」「採購」）就先在那裡新增目錄。發布時目錄必須存在；已發布的表單改選目錄後再發布，頁面選單與按鈕會搬到新目錄。沒有改選時不會動選單，管理員在選單管理手動調整的結果會保留。租戶管理員的角色需自行授權新目錄下的選單。

### 附件欄位

欄位型別選「附件」，按「附件設定」：允許的副檔名、最多幾個檔案、單檔大小上限。檔案存放位置（本機、網路路徑／File Server、FTP、R2）在「檔案儲存 → 儲存設定」，見 [storage.md](storage.md)。

- 欄位只存檔案編號（逗號分隔），列表與詳情資料多一個 `欄位名__files`（`[{id, name, size}]`）。
- 儲存時檢查檔案存在、屬於這張表單、沒被別筆資料使用、副檔名與大小符合；換檔與刪除資料時舊檔一併刪除。
- 簽核關卡的欄位權限同樣適用附件（可編輯 = 簽核人可上傳、移除）。
- 明細表不支援附件欄位；Excel 匯入不含附件，匯出顯示檔名。

## 三、資料表與演進規則

- 系統自動加欄位：`id`、`create_by`、`create_time`、`update_by`、`update_time`；樹表加 `parent_id`；明細加 `master_id`；綁簽核加 `wf_instance_id`、`wf_status`。這些名稱不能當欄位名。
- **只新增、不破壞**：重新發布時只會新增欄位與索引；已發布欄位**不能改型別**；設計裡移除欄位只是不再顯示，資料表欄位保留。已發布的表單不能改種類。
- 刪除表單設計預設**保留資料表**；選「連資料一起刪除」才會刪表。刪除租戶時，該租戶的自訂資料表一併清除。
- 支援 SQLite、MySQL、SQL Server、PostgreSQL（目前只有 SQLite 實測）。

## 四、綁定簽核流程

在基本設定選擇簽核流程（先在「簽核中心 → 流程管理」發布）。列表會出現「送簽」：

- 送簽時，表單欄位成為簽核的表單資料（可用於條件分支、「表單欄位指定簽核人」），單據標題用「標題欄位」。
- 簽核中、已核准的資料**鎖定**（不能修改、刪除、重送）；被否決、被撤回的可修改後重新送簽。
- 簽核結束自動回寫 `wf_status`（`approved`/`rejected`/`withdrawn`），並觸發「簽核核准後／否決後」規則與鉤子。
- 簽核單的業務編號是 `dyn:表單代碼:資料編號`。

### 關卡欄位權限（簽核人看到什麼、能改什麼）

在「簽核中心 → 流程管理」設計流程時，點開某個簽核關卡，有「表單欄位權限」區塊（要先把自訂表單的「簽核流程」綁到這個流程並發布，才會列出欄位）。每個欄位在這一關可以是：

| 模式 | 效果 |
|---|---|
| 唯讀（預設） | 看得到，不能改 |
| 可編輯 | 簽核人可以修改 |
| 必填 | 可以修改，而且**沒填不能按「同意」**（明細欄位則每一列都要填） |
| 隱藏 | 這一關看不到（單據明細、簽核資料都拿掉） |

明細表另外有「可新增列」「可刪除列」。

- **伺服器端強制**：不是只在畫面上藏。簽核人只能透過 `PUT /dyn/task/{待辦編號}` 修改，沒開放的欄位即使送出也不會被改；沒開放新增、刪除的明細列會被拒絕。
- 簽核人在單據明細看到「表單」區塊，有改動時按「同意」會先自動儲存。
- 修改後會同步更新簽核單的表單資料，所以條件分支用的是最新的值。
- 隱藏是針對簽核單檢視：曾被指派過的人，看不到他任何一關設為隱藏的欄位。若某人另外有該表單選單的「查詢」權限，從表單列表仍看得到全部——要隔離請不要授權該選單給簽核人。

### 修改紀錄

每次建立、修改、刪除、以及簽核關卡中的修改都會記錄：誰、什麼時候、在哪個關卡、哪個欄位、舊值與新值。列表每列有「紀錄」按鈕；API：`GET /dyn/data/{code}/{id}/changes`。明細在一般儲存時記錄為「整批更新幾列」，在簽核關卡中則逐列逐欄記錄。

## 五、簡單規則（不寫程式）

設計器的「規則」頁籤。時機：儲存前、儲存後、簽核核准後、簽核否決後。條件（全部成立才執行，不加條件則一律執行）：等於、不等於、大於、大於等於、小於、小於等於、屬於、包含、是空的、不是空的。動作：

- **設定欄位值**：值可用雙大括號包欄位名帶入欄位值（例如 `{{who}} 的假已核准`）。
- **擋下儲存**（僅儲存前）：顯示訊息給使用者。
- **發站內信**：給「使用者編號欄位」指定的人或固定使用者；需先啟用站內信通道。

## 六、程式鉤子（進階，寫擴充模組）

規則做不到的，寫 C# 擴充模組（見 [extensions.md](extensions.md)），實作 `IDynamicHook` 並註冊成服務：

```csharp
public class OrderHook : DynamicHookBase
{
    public override string FormCode => "order";          // 對應表單代碼

    public override IReadOnlyList<DynamicAction> Actions =>
        [new("close", "結案", Confirm: "確定結案？")];    // 列表多一顆按鈕（需 dyn:order:action 權限）

    public override async Task BeforeSaveAsync(DynamicContext ctx, CancellationToken ct)
    {
        // ctx.Row 是欄位名 → 值，可直接改；ctx.IsNew、ctx.Old、ctx.User、ctx.Details
        if ((decimal)ctx.Row["amount"]! < 0) throw new ServiceException("金額不能是負數");
        if (ctx.IsNew) ctx.Row["no"] = "SO-" + DateTime.Now.ToString("yyyyMMddHHmmss");
    }

    public override async Task<object?> ExecuteActionAsync(string key, DynamicContext ctx, CancellationToken ct)
    {
        // 呼叫核心框架：ctx.Services 就是 DI 容器
        var notifier = ctx.Services.GetRequiredService<INotifier>();
        await notifier.SendAsync(new NotifyRequest { /* … */ }, ct);
        return "已結案";                                    // 回傳字串會顯示給使用者
    }
}

// 在模組的 ConfigureServices：
services.AddScoped<IDynamicHook, OrderHook>();
```

可覆寫：`BeforeSaveAsync`、`AfterSaveAsync`、`BeforeDeleteAsync`、`AfterDeleteAsync`、`AfterWorkflowAsync`、`ExecuteActionAsync`。擲出 `ServiceException` 即擋下並顯示訊息。

### 呼叫核心框架邏輯

在鉤子裡取用核心服務一律透過 `ctx.Services`：

| 要做的事 | 取用 |
|---|---|
| 發通知（站內信、Email、LINE、微信） | `INotifier`（見 [notify.md](notify.md)） |
| 發起簽核 | `IWorkflowService.StartAsync`（見 [workflow.md](workflow.md)） |
| 讀寫自訂表單資料 | `DynamicService`：`ListAsync`、`GetRowAsync`、`SaveAsync`、`DeleteAsync`、`SubmitAsync` |
| 讀系統使用者、部門、角色 | `MarkKeDbContext` |
| 目前登入者 | `ctx.User` |

## 七、API

設計器（權限 `dyn:form:*`）：`GET /dyn/form/list`、`GET /dyn/form/published`、`GET /dyn/form/{id}`、`POST /dyn/form`（存草稿）、`POST /dyn/form/validate`、`POST /dyn/form/{id}/publish`、`GET /dyn/form/{id}/export`、`DELETE /dyn/form/{id}?dropData=`。

執行期（權限 `dyn:代碼:*`）：`GET /dyn/data/{code}/meta`、`GET …/list`（搜尋用欄位名；區間用 `欄位_from`、`欄位_to`；`orderBy`、`isAsc`、`pageNum`、`pageSize`）、`GET …/{id}`、`POST …`、`PUT …/{id}`、`DELETE …/{ids}`、`POST …/{id}/submit`、`POST …/{id}/action/{key}`。

## 八、匯出與匯入

**表單定義**：設計列表的「匯出」下載 `代碼.form.json`；「匯入」開啟設計器預填內容，確認後存草稿並發布。

**資料（Excel）**：單表與主表的列表頁有「匯出」「匯入」按鈕（權限 `dyn:代碼:export`、`dyn:代碼:import`）。
- 匯出：帶目前的搜尋條件，最多 10000 筆；標題是欄位顯示名稱，下拉顯示選項名稱，是／否顯示「是」「否」。
- 匯入：先在匯入視窗「下載模板」，照標題填寫；一次最多 5000 列；逐列處理，錯誤的列略過並回報行號（例如「第 4 列：「料號」必填」）。勾「已存在就更新」時，依第一個「唯一」欄位比對，有就更新、沒有就新增。
- 不支援樹表與明細表；主表只匯入主表欄位，明細請在頁面編輯。
- API：`POST /dyn/data/{code}/export`、`POST …/importTemplate`、`POST …/importData?updateSupport=0|1`（檔案欄位名 `file`）。

## 九、目前限制

- 關聯欄位只有字典、使用者、部門；不支援關聯到其他自訂表單。
- WinForm 設計器尚未提供；樹表、明細表沒有 Excel 匯出入。
- 列表一次只能依一個欄位排序；樹表一次載入全部。
- 只有 SQLite 實測過；MySQL／SQL Server／PostgreSQL 的 SQL 已寫好但未驗證。
