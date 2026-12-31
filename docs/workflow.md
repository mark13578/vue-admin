# 簽核引擎（引擎、API 與流程設計器）

核心內建（`src/MarkKe.Workflow`），與通知引擎一起載入。有引擎、API、流程設計器與使用者頁面（選單「簽核中心」），也可用 API 或程式（注入 `IWorkflowService`）操作。

## 使用者頁面（簽核中心）

| 選單 | 說明 |
|---|---|
| 發起申請 | 列出已發布的流程，點選後填標題、業務編號與表單資料送出；送出後直接開啟單據明細 |
| 我的待辦 | 輪到我處理的單據（含被退回需重新送出的）；雙擊或按「處理」 |
| 我的已辦 | 我處理過的單據與當時的處理結果 |
| 我發起的 | 我發起的單據與進度，可依狀態篩選 |
| 全部單據 | 管理員查詢所有單據（`wf:instance:list`） |
| 流程管理 | 流程設計器（下節） |

**單據明細**（各頁共用）：基本資料、表單資料、簽核紀錄時間軸、待辦明細。輪到你時出現處理區：同意、否決、退回上一關、退回起單人、轉交、加簽（加簽的人只有同意、退回給原簽核人、轉交）；被退回的單據顯示「重新送出」並可修改表單資料。起單人可撤回；暫停的單據管理員可恢復（可直接指定簽核人）。時間依瀏覽器時區顯示。

一般使用者要看到這些選單，需要在「角色管理」把「簽核中心」底下的選單授權給角色（管理員預設全有；新增租戶的管理員角色會自動取得）。

## 流程設計器

「流程管理」頁：新增、設計、匯出、匯入、發布、刪除草稿。設計視窗有兩種編輯方式，**共用同一份流程資料**，可以隨時切換：

- **簽核線（一般使用）**：像清單一樣一關一關排，每關設定簽核人來源、簽核方式、起單人就是簽核人時怎麼辦、逾時提醒。適合「工程師 → 主管 → 一級主管 → 總經理」這種單線流程。含分支或並簽的流程不是單線，這頁會提示改用進階。
- **進階（流程圖，bpmn.js）**：從左側拖曳節點（簽核、條件分支、並簽、開始、結束），點節點旁的箭頭連到下一個節點；點節點或連線，在右側設定。條件分支的條件與「其他情況」設在連線上。節點位置會一併儲存。

另外：**檢查**（列出所有問題）、**預覽簽核人**（假設某人起單，每個簽核節點會找到誰，找不到會說明原因——設計完先跑一次，確認不會因組織資料缺漏而暫停）。已發布的流程再編輯，儲存會產生新版本草稿，發布後才生效。

匯出的檔案（`markke-workflow/1`）只含流程圖，匯入到別的環境後要確認指定的使用者、角色、職務編號在該環境存在。

## 概念

- **流程定義**：一張流程圖（節點＋連線）。修改後發布會產生新版本；進行中的單據固定用起單時的版本。
- **單據**：每次起單產生一張，有表單資料（JSON）、狀態、待辦與簽核紀錄。
- **待辦**：簽核節點為每位簽核人產生一個待辦。

單據狀態：`running` 進行中、`paused` 暫停（找不到簽核人，等管理員處理）、`returned` 被退回給起單人、`approved` 核准、`rejected` 否決、`withdrawn` 撤回。

## 流程圖格式

```json
{
  "nodes": [
    { "id": "s", "type": "start", "name": "開始" },
    { "id": "mgr", "type": "approval", "name": "主管", "mode": "all", "selfRule": "skip", "timeoutHours": 24,
      "approvers": [ { "type": "deptLeader", "level": 1 } ] },
    { "id": "e", "type": "end", "name": "結束" }
  ],
  "edges": [ { "from": "s", "to": "mgr" }, { "from": "mgr", "to": "e" } ]
}
```

### 節點類型

| type | 說明 |
|---|---|
| `start` / `end` | 開始（一個、一條出線）／結束（至少一個） |
| `approval` | 簽核節點，產生待辦。一條出線 |
| `exclusive` | 條件分支：依連線上的條件只走一條；一條可標 `isDefault`（其他情況） |
| `parallelSplit` | 並簽分流：同時走所有出線 |
| `parallelJoin` | 並簽匯合：等所有進線都到才往下 |
| `subprocess` | 子流程：用另一個已發布的流程開一張子單，等它結束（見下方「子流程」）。一條出線 |

規則：不能有迴圈（要退回請用「退回」動作）、每個節點都要走得到、結束節點之前請用匯合節點收攏並行分支。發布時會完整檢查，錯誤訊息逐條列出；草稿可以先存不完整的。

### 簽核節點設定

- `mode`：`all` 會簽（全部同意）、`any` 或簽（任一人同意，其他人的待辦自動取消）、`ratio` 比例（同意人數達 `ratio`%，例如 60 表示 3 人要 2 人）。
- `selfRule`（簽核人剛好是起單人時）：`skip` 自動略過這一關（預設）、`up` 改找上一級（只對「部門主管」有效，其他來源等同 skip）、`allow` 照常簽（用在「回簽給起單人」）。
- `timeoutHours`：待辦逾時小時數，0 = 不逾時。

### 簽核人來源（`approvers`，可多個，會合併去重）

| type | 參數 | 說明 |
|---|---|---|
| `user` | `userId` | 指定使用者 |
| `role` | `roleId` | 該角色所有成員 |
| `post` | `postId` | 該職務（崗位）所有成員 |
| `deptPost` | `deptId`、`postId` | 指定部門裡擔任該職務的人 |
| `deptLeader` | `level` | 起單人的部門主管。1 = 所屬部門、2 = 上一層…；**該層部門沒設主管時往上找第一個有主管的** |
| `field` | `field` | 表單資料裡該欄位的使用者編號（單一值或陣列） |
| `initiator` | — | 起單人自己 |

使用的是核心的組織資料（部門主管 `leader_user_id`、使用者角色、職務），所以公司組織不同也不用改流程。已停用或已刪除的使用者不會被選為簽核人。

**找不到簽核人**（例如角色沒有成員、整條部門鏈都沒設主管）：單據進入 `paused`，並通知管理員（`wf.paused` 事件；若沒有任何規則接這個事件，會直接用站內信通知管理員，避免默默卡住）。管理員處理組織資料後呼叫「恢復」重新尋找，或直接指定簽核人。

### 條件

連線的 `conditions`（全部成立才算）：`{ "field": "amount", "op": "gt", "value": "10000" }`。`op`：`eq ne gt ge lt le in contains`；兩邊都能轉成數字就比數字，否則不分大小寫比字串；`in` 的值用逗號分隔。欄位不存在視為不成立。

## 簽核動作

| action | 說明 |
|---|---|
| `approve` | 同意 |
| `returnPrevious` | 退回上一關（重新找那一關的簽核人）。沒有上一關（第一關）等同退回起單人 |
| `returnInitiator` | 退回起單人：單據變 `returned`，起單人得到「重新送出」待辦 |
| `reject` | 否決：單據結束（`rejected`） |
| `transfer` | 轉交給別人（`toUserId`）；對方在同一關已有待辦則不能轉 |
| `addSign` | 加簽（`userIds`，最多 10 人）：被加簽的人先簽，都處理完原簽核人的待辦才恢復；加簽的人只能同意、退回（丟回原簽核人）或轉交 |
| `resubmit` | 起單人重新送出（可附 `data` 更新表單欄位），從第一關重跑 |

注意：退回會**取消同時進行中的其他並簽分支**。撤回：起單人可在結束前撤回。

## 通知事件

在「通知中心 → 通知規則」可選的事件；規則決定要不要發、用哪個範本與通道、發給誰（「參數指定使用者」可用下列 `…Id` 參數）。

**一鍵建立預設通知**：「流程管理」頁的「建立預設通知」會建立 8 個範本與規則（站內信）並啟用站內信通道：待辦通知簽核人；被退回、結案通知起單人；轉交、加簽通知對方；逾時同時通知簽核人與起單人；「起單」與「會簽表態」建立但預設停用。已存在的範本與規則不會改動；某個事件已有你自己的規則時會略過，不會重複通知；可重複執行。之後到通知中心可改通道（Email、LINE、微信）與對象。沒有執行這個動作、也沒有自己的規則時，不會發通知（`wf.paused` 例外，見上）。通知裡的連結會開啟該單據（`/workflow/todo?instanceId=單號`）。

| 事件 | 時機 | 主要參數 |
|---|---|---|
| `wf.started` | 起單 | `initiatorId` |
| `wf.task` | 新的待辦（含加簽完成後原簽核人恢復） | `assigneeId`、`node`、`dueTime` |
| `wf.vote` | 會簽表態（同一關多人時，每人處理都通知） | `voterId`、`voter`、`action`、`comment`、`initiatorId` |
| `wf.returned` | 退回 | `returnTo`（previous／initiator）、`comment`、`initiatorId` |
| `wf.transferred` | 轉交 | `assigneeId`（新對象）、`fromUserId`、`fromUser` |
| `wf.addsign` | 加簽 | `assigneeId`、`fromUserId` |
| `wf.overdue` | 待辦逾時（每個待辦只通知一次；每 5 分鐘檢查） | `assigneeId`、`initiatorId` |
| `wf.paused` | 流程暫停 | `reason`、`node` |
| `wf.finished` | 結案 | `result`（approved／rejected／withdrawn）、`resultText`、`initiatorId` |

共通參數：`instanceId`、`title`、`definition`、`businessKey`、`initiator`、`link`。通知失敗不會影響簽核本身。

## 給開發人員

```csharp
public class PurchaseService(IWorkflowService wf)
{
    public async Task SubmitAsync(Purchase p, long userId)
    {
        var inst = await wf.StartAsync(new StartRequest
        {
            DefinitionCode = "purchase",              // 使用目前已發布的版本
            InitiatorId = userId, Title = $"採購：{p.Title}",
            BusinessKey = p.Id.ToString(),            // 讓你之後從單據找回業務資料
            Data = new() { ["amount"] = p.Amount, ["reviewer"] = p.ReviewerId }
        });
    }
}

// 單據結束（核准、否決、撤回）時收到通知：實作並註冊
public class PurchaseListener : IWorkflowListener
{
    public Task OnFinishedAsync(WfInstance instance, string result, CancellationToken ct) { /* result = approved / rejected / withdrawn */ return Task.CompletedTask; }
}
services.AddSingleton<IWorkflowListener, PurchaseListener>();
```

## API

權限預設只有管理員；簽核人處理自己的待辦不需要特別權限。

| 方法 路徑 | 權限 | 說明 |
|---|---|---|
| `GET /wf/definition/list` | `wf:definition:list` | 每個代碼最新版本 |
| `GET /wf/definition/{id}` | `wf:definition:list` | 含流程圖與所有版本 |
| `POST /wf/definition` | `wf:definition:edit` | 儲存草稿（`code`、`name`、`graph`） |
| `POST /wf/definition/{id}/publish` | `wf:definition:publish` | 完整檢查後發布 |
| `POST /wf/definition/validate` | `wf:definition:list` | 只檢查，回傳錯誤清單 |
| `GET /wf/definition/{id}/export` | `wf:definition:list` | 匯出（匯入＝用同樣內容呼叫儲存） |
| `DELETE /wf/definition/{id}` | `wf:definition:remove` | 只能刪草稿 |
| `POST /wf/instance` | 登入即可 | 起單（起單人固定是自己） |
| `GET /wf/todo`、`/wf/done`、`/wf/instance/mine` | 登入即可 | 我的待辦／已辦／我發起的 |
| `GET /wf/instance/{id}` | 相關人或 `wf:instance:query` | 明細、待辦、簽核紀錄 |
| `POST /wf/task/{id}/act` | 本人的待辦 | `{ action, comment, toUserId, userIds, data }` |
| `POST /wf/instance/{id}/withdraw` | 起單人 | 撤回 |
| `POST /wf/instance/{id}/resume` | `wf:instance:resume` | 恢復暫停的單據（可附 `assignTo`） |
| `GET /wf/instance/list` | `wf:instance:list` | 管理員看全部 |

## 代理人、逾時自動處理、組織異動

### 代理人（簽核中心 → 個人簽核設定）
每個人管理自己的代理：指定代理人、期間、適用的流程（空白 = 全部）。期間內**新產生**的待辦直接交給代理人，待辦與簽核紀錄標示「代 某某」；已在你名下的待辦不受影響。不連鎖（代理人的代理人不會再接）；代理人已經是同一關的簽核人、已停用、或就是本人時，不代理。

### 逾時自動處理
簽核節點設了逾時時數後，可選逾時要做什麼（節點設定「逾時自動處理」）：只通知（預設）、自動同意、自動退回起單人、自動否決、轉給上級主管（簽核人所屬部門往上第一位可用的主管，簽核人本人不算；找不到就維持原狀並記一筆紀錄）。一律先發逾時通知，再執行；紀錄的意見會標「（逾時自動處理）」。自動同意**不會**檢查表單欄位的必填。被退回等待起單人重新送出的待辦只通知、不自動處理。

### 組織異動：重新指派待辦
「全部單據」頁的「重新指派待辦」（權限 `wf:task:reassign`）：把某人所有未處理的待辦改交給另一人（離職、調部門）。只改處理人，流程與關卡不變；對方在同一關已有待辦的會略過；每筆留下簽核紀錄並通知新的處理人。程式內可用 `IWorkflowService.ReassignAsync`。

### 流程版本
每次修改發布會成為新版本；**進行中的單據固定用起單當時的版本**，新單據才用新版（已有自動化測試）。

### 意見片語、簽名、列印
「個人簽核設定」頁可維護常用意見片語（處理待辦時點一下帶入意見欄）與簽名／電子章圖片（PNG／JPEG，200 KB 內）。單據明細的「列印」會開出可列印的簽核單：單據資料、每一關的簽核人、結果、意見、時間，同意的那一列附上簽名圖。表單資料以欄位名稱顯示（自訂表單則為送簽當下的資料快照）。

### 簽核報表（簽核中心 → 簽核報表，權限 `wf:report:list`）
依起單期間與流程統計：各流程件數、核准／否決／進行中、平均核准時數；各關卡平均處理時數與逾時率（找瓶頸）；卡最久的待辦前 10；處理人前 10。時數是實際經過的小時，不扣假日。

## 子流程

流程圖加一個 `subprocess` 節點（畫布上是「呼叫活動」圖示）：

```json
{ "id": "sub1", "type": "subprocess", "name": "法務會簽", "subDefinitionCode": "legal-review", "subOnReject": "reject", "subCopyBack": false }
```

- 走到這一關，引擎用 `subDefinitionCode` 目前**已發布的最新版本**開一張**獨立的子單**（有自己的待辦、紀錄與明細；起單人沿用主單，表單資料複製一份，不帶業務關聯 `businessKey`，所以子單結束不會去動主單對應的業務資料）。主單在這一關沒有待辦，只是等待。
- 子單**核准** → 主單往下走。`subCopyBack: true` 時，子單的表單資料併回主單（同名欄位以子單為準），預設不帶回。
- 子單**否決或撤回** → 依 `subOnReject`：`reject`（預設）主單也否決；`return` 主單退回起單人，重新送出後會起一張新的子單（舊的維持否決）。
- 子單被「退回起單人」**不影響**主單，由起單人在子單上重新送出。
- 主單這一關被取消（並簽的另一支退回、主單撤回或否決、結束）→ 還沒結束的子單**自動撤回**；之後子單的結果不會再影響主單。
- 巢狀最多 3 層；發布時檢查呼叫的流程已發布、不直接或繞一圈呼叫到自己、巢狀不超過上限。執行時找不到流程或超過層數，主單**暫停**並說明原因（管理員修好後「恢復」會重試）。
- 明細頁：子單顯示「來自主單 #…」，主單列出所有子單與狀態。
- 沒有做：子單與主單的欄位逐一對應、依明細筆數動態開多張子單、子流程獨立的逾時設定。

## 目前的限制（第二階段會處理）

- 發起申請的表單目前是自由的「欄位＝值」清單，還沒有表單設計（屬於描述式引擎的範圍）。
- 沒有待辦數量徽章與待辦的首頁提醒；通知要靠通知規則發送。
- 並簽分流與匯合在畫布上共用同一個符號，依連線數自動判斷（進線多於一條為匯合）。
- 逾時只通知，沒有自動處理（自動同意、自動轉交）。
- 簽核人解析結果在節點啟動時決定；之後組織異動不會改動已產生的待辦。
- 只在 SQLite 測過（資料表由擴充模組的自動補齊機制建立）。
- 預設沒有通知範本與規則，需要一鍵建立預設值的功能（第二階段）。
