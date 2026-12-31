using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using MarkKe.Common.Abstractions;
using MarkKe.Data;
using MarkKe.Framework.Extensions;

namespace MarkKe.Dynamic;

/// <summary>描述式引擎：用設定描述資料表與增刪改查頁面，執行期由通用頁面與 API 運作，不用編譯、不用重建前端。</summary>
public class DynamicModule : IMarkKeExtension
{
    public string Name => "描述式引擎";
    public string Version => "1.0.0";

    public void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        services.AddDbContext<DynamicDbContext>((sp, o) => o.UseMarkKeDatabase(sp, configuration));
        services.AddScoped<DynamicStore>();
        services.AddScoped<DynamicService>();
        services.AddScoped<DynamicDesigner>();
        services.AddScoped<ITenantDataCleaner, DynamicTenantCleaner>();
        services.AddSingleton<MarkKe.Workflow.IWorkflowListener, DynamicWorkflowListener>();
        services.AddScoped<MarkKe.Workflow.IWorkflowActionGuard, DynamicWorkflowGuard>();
        services.AddScoped<MarkKe.Storage.IFileAccessPolicy, DynamicFilePolicy>();
        services.AddScoped<MarkKe.Workflow.IWorkflowDataFilter, DynamicDataFilter>();
    }

    public async Task InitializeAsync(IServiceProvider services, CancellationToken ct)
    {
        await ExtensionTables.EnsureCreatedAsync(services.GetRequiredService<DynamicDbContext>(), ct);
        await ExtensionMenus.EnsureAsync(services.GetRequiredService<MarkKeDbContext>(), parentMenuId: 0,
        [
            new ExtensionMenu
            {
                Name = "自訂表單", Type = "M", Path = DynamicMenus.DirectoryPath, Icon = "form", Order = 8,
                Children =
                [
                    new ExtensionMenu
                    {
                        Name = "表單設計", Type = "C", Path = "designer", Component = "dynamic/designer/index", Perms = "dyn:form:list", Icon = "build", Order = 1,
                        Children =
                        [
                            new() { Name = "設計儲存", Type = "F", Perms = "dyn:form:edit", Order = 1 },
                            new() { Name = "設計發布", Type = "F", Perms = "dyn:form:publish", Order = 2 },
                            new() { Name = "設計刪除", Type = "F", Perms = "dyn:form:remove", Order = 3 },
                        ]
                    }
                ]
            }
        ], ct);
    }
}

public class DynamicTenantCleaner : ITenantDataCleaner
{
    private readonly DynamicDbContext _db;
    private readonly DynamicStore _store;
    public DynamicTenantCleaner(DynamicDbContext db, DynamicStore store) { _db = db; _store = store; }

    public async Task DeleteTenantDataAsync(long tenantId, CancellationToken ct = default)
    {
        var forms = await _db.Forms.IgnoreQueryFilters().Where(f => f.TenantId == tenantId).ToListAsync(ct);
        foreach (var f in forms) await _store.DropTableAsync(f.TableName, ct);
        _db.Forms.RemoveRange(forms);
        await _db.SaveChangesAsync(ct);
    }
}
