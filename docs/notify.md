# 通知引擎

核心內建的通知模組（`src/MarkKe.Notify`），提供四個通道：**Email、LINE、微信公眾號、站內信**。重點不是「多兩個發送函式」，而是讓開發人員在程式裡**一行就能發通知**，讓管理者在後台自己決定「什麼事件、誰、用哪個通道、收到什麼內容」。簽核引擎等後續功能會直接使用它。

選單在「通知中心」：我的通知、通道設定、通知範本、通知規則、發送紀錄。每個租戶各自設定自己的通道與金鑰，資料互相隔離。

## 一、概念

| 名詞 | 說明 |
|---|---|
| 通道 | Email／LINE／微信／站內信，各自有設定與啟用開關 |
| 範本 | 標題、內容、連結，可用 `{{參數名}}` 插入參數 |
| 事件 | 程式發出的「某件事發生了」，例如 `approve.todo`；由核心與擴充模組註冊，後台可選 |
| 規則 | 事件 → 範本 → 通道 → 收件對象 |
| 綁定 | 使用者把自己的 LINE／微信帳號綁到系統帳號，之後才能「指名」發給他 |

三種用法，由簡單到彈性：

1. **事件＋規則（建議）**：程式只說「發生了什麼」，誰收到、用什麼通道交給管理者在後台設定。日後要加通道或換收件人，不用改程式。
2. **範本直接發送**：程式指定範本與收件人。
3. **完全自訂**：程式自己組標題與內容。

## 二、程式裡怎麼用

在任何服務或 Controller 注入 `INotifier`（命名空間 `MarkKe.Notify`）：

```csharp
public class LeaveService(INotifier notifier)
{
    public async Task SubmitAsync(Leave leave)
    {
        // 用法 1：發出事件，後台規則決定誰收到、走哪些通道
        await notifier.PublishAsync("leave.submitted",
            new Dictionary<string, string>
            {
                ["subject"]    = "請假單 " + leave.No,
                ["applicant"]  = leave.ApplicantName,
                ["approverId"] = leave.ApproverUserId.ToString(),   // 規則可用「由事件參數決定」取得收件人
                ["id"]         = leave.Id.ToString(),
            });

        // 用法 2：指定範本與收件人（通道留空 = 所有已啟用的通道）
        await notifier.SendTemplateAsync("leave.result",
            [NotifyRecipient.User(leave.ApplicantUserId)],
            new Dictionary<string, string> { ["result"] = "核准" },
            channels: ["line", "inapp"]);

        // 用法 3：完全自訂；收件人可以是系統使用者，也可以直接給 Email
        await notifier.SendAsync(new NotifyRequest
        {
            Recipients = [NotifyRecipient.User(1), NotifyRecipient.Mail("boss@example.com")],
            Title = "月結完成", Content = "本月結帳已完成", Link = "/report/month"
        });
    }
}
```

重點行為：

- **發送失敗不會丟例外**，結果在回傳的 `NotifyResult`（每位收件人、每個通道一筆：`success`／`failed`／`skipped`），並寫進「發送紀錄」。通知失敗不應該讓你的主流程（例如送出請假單）跟著失敗。
- 通道沒啟用、收件人沒有 Email、使用者尚未綁定 LINE／微信，都記為 `skipped` 並說明原因，不會報錯。
- 同一位使用者在同一次發送只會收到一次（規則裡多個對象重複時自動去重）。
- 沒有符合的規則時，`PublishAsync` 什麼都不做。

### 註冊自己的事件

讓後台「通知規則」選得到你的事件（並顯示可用參數，方便撰寫範本）。在擴充模組的 `ConfigureServices`：

```csharp
services.AddNotifyEvent("leave.submitted", "請假單送出", ["subject", "applicant", "approverId", "id"]);
```

事件代碼建議用 `模組.動作`。不註冊也能發，只是後台下拉選單找不到，要手動輸入代碼。

### 擴充模組有自己的資料時：刪除租戶要一併清掉

```csharp
services.AddScoped<ITenantDataCleaner, MyCleaner>();   // 刪除租戶時會呼叫 DeleteTenantDataAsync(tenantId)
```

通知模組自己就是這樣清掉該租戶的通道、範本、規則、紀錄與站內信。

## 三、各通道設定

### Email
「通道設定 > Email」填 SMTP 伺服器、連接埠、帳號密碼。Gmail 請用「應用程式密碼」並使用 587 加 SSL。收件地址取自使用者資料的「電子郵件」。

### LINE（Messaging API）
1. 到 LINE Developers 建立 Provider 與 **Messaging API** 頻道。
2. 取得 **Channel access token（長期）** 與 **Channel secret**，填到「通道設定 > LINE」。
3. 頁面上的**回呼網址**（`/notify/webhook/line/{租戶代碼}`，需為 HTTPS 且外部可連）填到頻道的 Webhook URL，開啟 Use webhook。
4. 注意 LINE 官方帳號有**每月訊息則數上限**（依方案），超過會發送失敗，原因會顯示在發送紀錄。

### 微信公眾號
1. 公眾號後台「基本配置」取得 **AppID、AppSecret**，並自訂一組 **Token**，填到「通道設定 > 微信公眾號」。
2. 伺服器地址（URL）填頁面上的**回呼網址**（`/notify/webhook/wechat/{租戶代碼}`），**訊息加解密方式選「明文模式」**（本版不支援加密模式）。
3. 公眾號 IP 白名單要加入本伺服器的對外 IP，否則取得 access_token 會失敗。
4. 兩種訊息：
   - **客服訊息**（範本沒填微信模板編號時使用）：使用者 **48 小時內與公眾號互動過**才收得到。
   - **模板訊息**：範本填「微信模板編號」與「欄位對應」（JSON，值可用 `{{參數}}`）。**需要已認證的服務號**，訂閱號與個人號沒有此權限。
5. access_token 由系統自動取得、快取並在過期時重取。

### 站內信
不用設定，啟用即可；通知出現在使用者的「我的通知」。收件人必須是系統使用者。

## 四、LINE／微信帳號綁定

要「指名」發給某位使用者，必須先知道他的 LINE userId／微信 openid。流程：

1. 使用者到「通知中心 > 我的通知」，按「取得綁定碼」（6 位數字，10 分鐘內有效，只能用一次）。
2. 把這組數字傳給公司的 LINE 官方帳號或微信公眾號。
3. 回呼網址收到後完成綁定，並回覆「綁定成功」。

一個 LINE／微信帳號只能綁一位使用者，一位使用者每個通道只留一個綁定；重新綁定會取代舊的。

## 五、安全

- 回呼網址免登入，改用**簽章驗證**：LINE 驗 `X-Line-Signature`（HMAC-SHA256），微信驗 `signature`（SHA1）。簽章不符一律拒絕；租戶不存在或通道未啟用也拒絕。
- 機密欄位（密碼、Token、Secret）在後台只顯示遮蔽字元，留空或不改就沿用舊值。金鑰存在資料庫（與其他設定相同），請把資料庫備份與權限當作敏感資料管理。
- 微信 XML 解析已關閉外部實體（防 XXE）。

## 六、這一版沒有做的事

- LINE／微信**登入綁定**（用 LINE 或微信登入系統）：先不做，之後視需求加。
- 網頁推播（PWA／Web Push）：通道介面（`INotifyChannel`）已能擴充，尚未實作。
- 失敗自動重試與排程發送：目前失敗只記錄，不重送。
- 微信加密模式、LINE 的 Flex Message／圖片等格式：目前只發文字。
- 群發與大量發送的節流：逐一發送，適合簽核、提醒這類量級。
