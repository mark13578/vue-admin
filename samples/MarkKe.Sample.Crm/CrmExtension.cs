using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using MarkKe.Data;
using MarkKe.Framework.Extensions;

namespace MarkKe.Sample.Crm;

/// <summary>客戶管理模組的進入點。</summary>
public class CrmExtension : IMarkKeExtension
{
    public string Name => "客戶管理";
    public string Version => "1.0.0";

    public void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        // 自己的 DbContext，連到跟 MarkKe 同一個資料庫
        services.AddDbContext<CrmDbContext>((sp, o) => o.UseMarkKeDatabase(sp, configuration));
        services.AddScoped<CustomerService>();
    }

    public async Task InitializeAsync(IServiceProvider services, CancellationToken ct)
    {
        // 1. 資料表：第一次啟動時建立
        var crm = services.GetRequiredService<CrmDbContext>();
        await ExtensionTables.EnsureCreatedAsync(crm, ct);

        // 2. 選單：最上層「客戶管理」目錄 > 「客戶列表」頁面 > 四個按鈕權限
        var db = services.GetRequiredService<MarkKeDbContext>();
        await ExtensionMenus.EnsureAsync(db, parentMenuId: 0,
        [
            new ExtensionMenu
            {
                Name = "客戶管理", Type = "M", Path = "crm", Icon = "peoples", Order = 10,
                Children =
                [
                    new ExtensionMenu
                    {
                        Name = "客戶列表", Type = "C", Path = "customer", Component = "custom/crm/customer/index",
                        Perms = "crm:customer:list", Icon = "user", Order = 1,
                        Children =
                        [
                            new ExtensionMenu { Name = "客戶查詢", Type = "F", Perms = "crm:customer:query", Order = 1 },
                            new ExtensionMenu { Name = "客戶新增", Type = "F", Perms = "crm:customer:add", Order = 2 },
                            new ExtensionMenu { Name = "客戶修改", Type = "F", Perms = "crm:customer:edit", Order = 3 },
                            new ExtensionMenu { Name = "客戶刪除", Type = "F", Perms = "crm:customer:remove", Order = 4 },
                        ]
                    }
                ]
            }
        ], ct);
    }
}
