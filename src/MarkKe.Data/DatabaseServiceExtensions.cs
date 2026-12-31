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

        services.AddDbContext<MarkKeDbContext>(options => options.UseMarkKeDatabase(configuration));

        return services;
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
