# 部落格（選用擴充模組）

`extensions/MarkKe.Blog`：不是核心的一部分，需要時才安裝。後台管理文章、分類、標籤與留言；前台是**免登入的公開頁面**，由伺服器直接產生 HTML（搜尋引擎抓得到，也不用重新建置前端）。每個租戶有自己獨立的一份部落格。

## 安裝

1. 建置模組（會產出可直接部署的資料夾）：

   ```powershell
   dotnet build extensions/MarkKe.Blog -c Release
   ```

2. 把 `extensions\MarkKe.Blog\bin\Release\net10.0\package\MarkKe.Blog` **整個資料夾**複製到安裝目錄的 `Extensions` 下（例如 `C:\Program Files\MarkKe\Extensions\MarkKe.Blog`）。資料夾裡有 `MarkKe.Blog.dll` 與它自己的相依套件 `Markdig.dll`，兩個都要。
3. 重新啟動服務。啟動時自動建立資料表與「部落格」選單（文章管理、分類管理、標籤管理、留言管理），並授權給租戶管理員；其他角色要在角色管理自行勾選。
4. 後台的管理頁面在安裝包的前端裡（`ui/src/views/custom/blog`），使用 1.3.1 之後的安裝程式即已包含。

移除：刪掉 `Extensions\MarkKe.Blog` 資料夾並重啟。資料表與資料保留，不會被刪除。

## 前台網址

| 網址 | 說明 |
|---|---|
| `/blog` | 導向預設租戶 `/blog/default` |
| `/blog/{租戶代碼}` | 文章列表；可加 `?q=搜尋字`、`?category=分類編號`、`?tag=標籤編號`、`?page=頁數` |
| `/blog/{租戶代碼}/post/{文章編號}` | 文章與留言 |
| `/blog/{租戶代碼}/feed.xml` | RSS（最新 20 篇） |

單租戶使用時租戶代碼就是 `default`。租戶不存在、已停用或到期回 404。頁面標題使用**租戶名稱**。後台「文章管理」頁最上方會顯示目前租戶的前台網址。

### 為什麼後台選單路徑是 `blogmgr`
安裝包由後端同時提供前端，沒有 `/prod-api` 前綴的網址一律交給前端單頁應用。模組用 `PublicPathPrefix("/blog")` 向核心登記「`/blog` 開頭的網址是公開頁面，不要交給前端」，所以後台頁面的路徑不能也叫 `/blog`，否則重新整理後台頁面時會被當成前台。

## 功能與規則

- **文章**：Markdown 撰寫（後台可即時預覽）、摘要（留空自動取內文開頭）、封面、分類、標籤（直接輸入新標籤會自動建立，大小寫視為同一個）、置頂、是否開放留言、草稿／已發布。第一次發布時記錄發布時間。
- **分類**：有文章使用時不能刪除。**標籤**：刪除標籤不會刪除文章。
- **留言**：預設**需審核**才會顯示。設定 `Blog:CommentsRequireApproval=false` 改為直接顯示。
- 圖片：Markdown 用 `![說明](網址)`。可先用後台的上傳功能取得網址（`/profile/...`），或使用任何外部圖床。

## 安全

- 文章是後台使用者寫的，仍視為不可信：Markdown 裡的**原始 HTML 一律關閉**（`<script>`、`onerror=` 都不會執行），連結與圖片只允許 `http`、`https`、`mailto` 與站內路徑，`javascript:` 會被換成 `#`。封面網址同樣檢查。
- 訪客輸入的暱稱、留言一律編碼後輸出；留言只存純文字。
- 留言防濫用：同一個 IP 10 分鐘最多 5 則；隱藏的「蜜罐」欄位被填的視為機器人，假裝成功但不寫入；暱稱最長 50 字、留言最長 1000 字。IP 取自連線位址，放在反向代理後面時要設定轉送標頭（ForwardedHeaders），否則所有人看起來是同一個 IP。
- 後台 API（`/blogadmin/*`）都要登入與權限：`blog:article:*`、`blog:category:*`、`blog:tag:*`、`blog:comment:*`。

## 給開發人員：公開頁面的做法（可套用到其他模組）

這個模組同時示範了「擴充模組怎麼提供免登入頁面」：

```csharp
// 1. 向核心登記公開網址前綴，前端託管時才不會把它轉成 index.html
services.AddSingleton(new PublicPathPrefix("/blog"));

// 2. Controller 標 [AllowAnonymous]；匿名請求不會有登入者，租戶要自己從網址決定
[AllowAnonymous, ApiController, Route("blog")]
public class BlogPublicController : ControllerBase { ... }
```

匿名請求沒有租戶資訊，所以模組用一個 action filter 依網址的租戶代碼呼叫 `TenantContext.Use(...)`，之後 `BlogDbContext` 的查詢篩選就自動只看到該租戶的資料。原始碼見 `extensions/MarkKe.Blog/BlogPublicController.cs`。

## 這一版沒有做的事

- **隨筆**（短文）、**留言板**、**友情連結**、**檔案管理**：參考專案有這些，這版先做文章，需要再加。
- 留言回覆（巢狀）、留言通知（可接通知引擎，`INotifier`）、文章草稿預覽連結、置頂以外的排序。
- 所見即所得編輯器：目前是 Markdown 加預覽。
- 版面主題：前台版型寫在模組裡（簡潔、響應式），要大幅客製可改 `BlogPublicController` 的版型，或之後再抽成可替換的範本。
- 參考了 [ruo-yi-vue-blog](https://gitee.com/Ning310975876/ruo-yi-vue-blog)（MIT）的功能範圍，未使用其程式碼。
