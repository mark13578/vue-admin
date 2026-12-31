using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using MarkKe.Common.Abstractions;
using MarkKe.Data;
using MarkKe.Framework.Extensions;

namespace MarkKe.Storage;

/// <summary>共用檔案儲存：業務附件放到本機、網路路徑、FTP 或 Cloudflare R2；其他模組注入 <see cref="StorageService"/> 使用。</summary>
public class StorageModule : IMarkKeExtension
{
    public string Name => "檔案儲存";
    public string Version => "1.0.0";

    public void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        services.AddDbContext<StorageDbContext>((sp, o) => o.UseMarkKeDatabase(sp, configuration));
        services.AddScoped<StorageService>();
        services.AddHttpClient("storage-r2");
        services.AddScoped<ITenantDataCleaner, StorageTenantCleaner>();
    }

    public async Task InitializeAsync(IServiceProvider services, CancellationToken ct)
    {
        await ExtensionTables.EnsureCreatedAsync(services.GetRequiredService<StorageDbContext>(), ct);
        await ExtensionMenus.EnsureAsync(services.GetRequiredService<MarkKeDbContext>(), parentMenuId: 0,
        [
            new ExtensionMenu
            {
                Name = "檔案儲存", Type = "M", Path = "storage", Icon = "upload", Order = 9,
                Children =
                [
                    new ExtensionMenu
                    {
                        Name = "儲存設定", Type = "C", Path = "setting", Component = "storage/config/index", Perms = "storage:config:list", Icon = "documentation", Order = 1,
                        Children = [new() { Name = "設定修改", Type = "F", Perms = "storage:config:edit", Order = 1 }]
                    }
                ]
            }
        ], ct);
    }
}

public class StorageTenantCleaner : ITenantDataCleaner
{
    private readonly StorageService _svc;
    public StorageTenantCleaner(StorageService svc) => _svc = svc;
    public Task DeleteTenantDataAsync(long tenantId, CancellationToken ct = default) => _svc.DeleteTenantFilesAsync(ct);
}
