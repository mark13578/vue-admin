using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using MarkKe.Common.Abstractions;

namespace MarkKe.Data;

public static class DatabaseServiceExtensions
{
    public static IServiceCollection AddMarkKeDatabase(this IServiceCollection services, IConfiguration configuration)
    {
        // 目前租戶：預設實作每個請求一份。延伸專案可在呼叫 AddMarkKeDatabase 之前註冊自己的 ITenantContext 取代。
        services.TryAddScoped<TenantContext>();
        services.TryAddScoped<ITenantContext>(sp => sp.GetRequiredService<TenantContext>());

        services.TryAddSingleton(sp => new TenantConnectionRouter(sp.GetRequiredService<IConfiguration>()));
        services.TryAddScoped<CentralDb>();
        services.AddDbContext<MarkKeDbContext>((sp, options) => options.UseMarkKeDatabase(sp, configuration));

        return services;
    }

    /// <summary>同上，另外啟用租戶資料庫路由（租戶有專屬資料庫時連到那裡）。擴充模組的 DbContext 請用這個：<c>AddDbContext&lt;T&gt;((sp, o) =&gt; o.UseMarkKeDatabase(sp, configuration))</c>。</summary>
    public static DbContextOptionsBuilder UseMarkKeDatabase(this DbContextOptionsBuilder options, IServiceProvider services, IConfiguration configuration)
    {
        options.UseMarkKeDatabase(configuration);
        if (services.GetService<TenantConnectionRouter>() is { } router) options.AddInterceptors(router);
        return options;
    }

    /// <summary>
    /// 依設定（<c>Database:Provider</c>、<c>ConnectionStrings:Default</c>）連到 MarkKe 使用的同一個資料庫。
    /// 擴充模組定義自己的 DbContext 時用這個，就會跟著使用者選的資料庫（SQLite／MySQL／SQL Server／PostgreSQL）。
    /// </summary>
    public static DbContextOptionsBuilder UseMarkKeDatabase(this DbContextOptionsBuilder options, IConfiguration configuration)
    {
        var provider = (configuration["Database:Provider"] ?? "Sqlite").Trim().ToLowerInvariant();
        var connStr = configuration.GetConnectionString("Default")
            ?? configuration["Database:ConnectionString"]
            ?? "Data Source=markke.db";
        switch (provider)
        {
            case "mysql":
            case "mariadb":
                return options.UseMySQL(connStr);
            case "sqlserver":
            case "mssql":
                return options.UseSqlServer(connStr);
            case "postgresql":
            case "postgres":
            case "npgsql":
                return options.UseNpgsql(connStr);
            default:
                return options.UseSqlite(connStr);
        }
    }
}

/// <summary>
/// 永遠連到主資料庫的 <see cref="MarkKeDbContext"/>（租戶清單、租戶資訊都放在主資料庫）。
/// 一般的 MarkKeDbContext 會跟著目前租戶連到該租戶的專屬資料庫，查租戶資訊要用這個。
/// </summary>
public sealed class CentralDb
{
    private readonly IServiceProvider _sp;
    public CentralDb(IServiceProvider sp) => _sp = sp;

    /// <summary>建立一個連到主資料庫的內容（呼叫端負責 Dispose）。</summary>
    public MarkKeDbContext Create()
        => new(_sp.GetRequiredService<DbContextOptions<MarkKeDbContext>>(), new TenantContext());
}
