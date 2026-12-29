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
        var provider = (configuration["Database:Provider"] ?? "Sqlite").Trim().ToLowerInvariant();
        var connStr = configuration.GetConnectionString("Default")
            ?? configuration["Database:ConnectionString"]
            ?? "Data Source=markke.db";

        // 目前租戶：預設實作每個請求一份。延伸專案可在呼叫 AddMarkKeDatabase 之前註冊自己的 ITenantContext 取代。
        services.TryAddScoped<TenantContext>();
        services.TryAddScoped<ITenantContext>(sp => sp.GetRequiredService<TenantContext>());

        services.AddDbContext<MarkKeDbContext>(options =>
        {
            switch (provider)
            {
                case "mysql":
                case "mariadb":
                    options.UseMySQL(connStr);
                    break;
                case "sqlserver":
                case "mssql":
                    options.UseSqlServer(connStr);
                    break;
                case "postgresql":
                case "postgres":
                case "npgsql":
                    options.UseNpgsql(connStr);
                    break;
                case "sqlite":
                default:
                    options.UseSqlite(connStr);
                    break;
            }
        });

        return services;
    }
}
