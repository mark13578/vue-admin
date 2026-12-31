using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using MarkKe.Common.Core.Domain;
using MarkKe.Data;
using MarkKe.Framework.Extensions;
using MarkKe.Framework.Security;

namespace MarkKe.Sample.Extension;

/// <summary>範例模組：一個服務、一支 API、一個選單頁面。複製這個專案當作自己模組的起點。</summary>
public class SampleExtension : IMarkKeExtension
{
    public string Name => "範例模組";
    public string Version => "1.0.0";

    public void ConfigureServices(IServiceCollection services, IConfiguration configuration)
        => services.AddSingleton<GreetingService>();          // 在這裡註冊自己的服務

    public async Task InitializeAsync(IServiceProvider services, CancellationToken ct)
    {
        // 補選單（可重複執行，已存在的不會被覆寫）。頁面元件放在前端 ui/src/views/custom/sample/index.vue
        var db = services.GetRequiredService<MarkKeDbContext>();
        await ExtensionMenus.EnsureAsync(db, parentMenuId: 0,
        [
            new ExtensionMenu
            {
                Name = "範例模組", Type = "M", Path = "sample", Icon = "star", Order = 20,
                Children =
                [
                    new ExtensionMenu
                    {
                        Name = "打招呼", Type = "C", Path = "hello", Component = "custom/sample/index",
                        Perms = "sample:hello:list", Icon = "message", Order = 1
                    }
                ]
            }
        ], ct);
    }
}

public class GreetingService
{
    public string Greet(string name) => $"哈囉，{name}！這句話來自擴充模組。";
}

[Authorize]
[ApiController]
[Route("sample/hello")]
public class SampleController : ControllerBase
{
    private readonly GreetingService _greeting;
    public SampleController(GreetingService greeting) => _greeting = greeting;

    [RequirePermission("sample:hello:list")]
    [HttpGet]
    public IActionResult Get()
    {
        var user = (HttpContext.Items["LoginUser"] as LoginUser)?.User.UserName ?? "訪客";
        var ajax = AjaxResult.Success();
        ajax["data"] = _greeting.Greet(user);
        return Ok(ajax);
    }
}
