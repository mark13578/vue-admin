using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using MarkKe.Data;
using MarkKe.Framework.Extensions;

namespace MarkKe.Notify;

/// <summary>通知引擎（Email、LINE、微信公眾號、站內信）。以內建的擴充模組方式載入。</summary>
public class NotifyModule : IMarkKeExtension
{
    public string Name => "通知引擎";
    public string Version => "1.0.0";

    public void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        services.AddDbContext<NotifyDbContext>((sp, o) => o.UseMarkKeDatabase(sp, configuration));
        services.AddHttpClient(NotifyHttp.ClientName, c => c.Timeout = TimeSpan.FromSeconds(15));
        services.TryAddSingleton<ISmtpSender, SmtpClientSender>();
        services.AddScoped<INotifyChannel, EmailChannel>();
        services.AddScoped<INotifyChannel, LineChannel>();
        services.AddScoped<INotifyChannel, WeChatChannel>();
        services.AddScoped<INotifyChannel, InAppChannel>();
        services.AddScoped<INotifier, NotifierService>();
        services.AddScoped<BindingService>();
        services.AddScoped<ITenantDataCleaner, NotifyTenantCleaner>();
        services.AddSingleton<NotifyEventCatalog>();
        services.AddNotifyEvent("notify.test", "測試通知", ["message"]);
    }

    public async Task InitializeAsync(IServiceProvider services, CancellationToken ct)
    {
        await ExtensionTables.EnsureCreatedAsync(services.GetRequiredService<NotifyDbContext>(), ct);

        var db = services.GetRequiredService<MarkKeDbContext>();
        await ExtensionMenus.EnsureAsync(db, parentMenuId: 0,
        [
            new ExtensionMenu
            {
                Name = "通知中心", Type = "M", Path = "notify", Icon = "message", Order = 8,
                Children =
                [
                    Page("我的通知", "my", "notify/my/index", "notify:my:list", "message", 0),
                    Page("通道設定", "channel", "notify/channel/index", "notify:channel:query", "edit", 1,
                        ("通道修改", "notify:channel:edit")),
                    Page("通知範本", "template", "notify/template/index", "notify:template:list", "documentation", 2,
                        ("範本查詢", "notify:template:query"), ("範本新增", "notify:template:add"), ("範本修改", "notify:template:edit"), ("範本刪除", "notify:template:remove")),
                    Page("通知規則", "rule", "notify/rule/index", "notify:rule:list", "list", 3,
                        ("規則查詢", "notify:rule:query"), ("規則新增", "notify:rule:add"), ("規則修改", "notify:rule:edit"), ("規則刪除", "notify:rule:remove")),
                    Page("發送紀錄", "log", "notify/log/index", "notify:log:list", "form", 4,
                        ("紀錄清除", "notify:log:remove")),
                ]
            }
        ], ct);
    }

    private static ExtensionMenu Page(string name, string path, string component, string perms, string icon, int order, params (string Name, string Perms)[] buttons)
        => new()
        {
            Name = name, Type = "C", Path = path, Component = component, Perms = perms, Icon = icon, Order = order,
            Children = buttons.Select((b, i) => new ExtensionMenu { Name = b.Name, Type = "F", Perms = b.Perms, Order = i + 1 }).ToList()
        };
}

public static class NotifyServiceExtensions
{
    /// <summary>註冊一個可在「通知規則」選擇的事件。擴充模組在 ConfigureServices 呼叫。</summary>
    public static IServiceCollection AddNotifyEvent(this IServiceCollection services, string code, string name, IEnumerable<string>? parameters = null)
        => services.AddSingleton(new NotifyEventDefinition(code, name, (parameters ?? []).ToList()));
}

/// <summary>刪除租戶時清掉它的通知資料。</summary>
public class NotifyTenantCleaner : ITenantDataCleaner
{
    private readonly NotifyDbContext _db;
    public NotifyTenantCleaner(NotifyDbContext db) => _db = db;

    public async Task DeleteTenantDataAsync(long tenantId, CancellationToken ct = default)
    {
        await _db.Channels.IgnoreQueryFilters().Where(x => x.TenantId == tenantId).ExecuteDeleteAsync(ct);
        await _db.Templates.IgnoreQueryFilters().Where(x => x.TenantId == tenantId).ExecuteDeleteAsync(ct);
        await _db.Rules.IgnoreQueryFilters().Where(x => x.TenantId == tenantId).ExecuteDeleteAsync(ct);
        await _db.Logs.IgnoreQueryFilters().Where(x => x.TenantId == tenantId).ExecuteDeleteAsync(ct);
        await _db.Bindings.IgnoreQueryFilters().Where(x => x.TenantId == tenantId).ExecuteDeleteAsync(ct);
        await _db.Inbox.IgnoreQueryFilters().Where(x => x.TenantId == tenantId).ExecuteDeleteAsync(ct);
    }
}
