using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace MarkKe.Framework.Extensions;

/// <summary>
/// 擴充模組：客製功能做成獨立的 .dll，放進伺服器的 <c>Extensions</c> 資料夾，重新啟動就會自動載入，
/// 不必修改或重新建置 MarkKe 本身。一個 .dll 裡寫一個實作這個介面的公開類別（需要無參數建構式）。
/// 模組裡的 Controller 會自動加入路由，服務可以在 <see cref="ConfigureServices"/> 註冊。
/// </summary>
public interface IMarkKeExtension
{
    /// <summary>模組名稱（顯示在記錄與 /system/extension 清單）。</summary>
    string Name { get; }

    /// <summary>模組版本（顯示用）。</summary>
    string Version => "1.0.0";

    /// <summary>註冊服務（相依性注入）。在主程式建置完成前呼叫。</summary>
    void ConfigureServices(IServiceCollection services, IConfiguration configuration);

    /// <summary>
    /// 資料庫建立／升級完成後呼叫一次（每次啟動都會，所以要能重複執行）：適合建立模組自己的資料表、補選單。
    /// 傳入的是一個新建的服務範圍，可以取得 <c>MarkKeDbContext</c> 等服務。
    /// </summary>
    Task InitializeAsync(IServiceProvider services, CancellationToken cancellationToken) => Task.CompletedTask;
}
