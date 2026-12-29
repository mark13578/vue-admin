using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace MarkKe.Data;

public static class DatabaseServiceExtensions
{
    public static IServiceCollection AddMarkKeDatabase(this IServiceCollection services, IConfiguration configuration)
    {
        var provider = (configuration["Database:Provider"] ?? "Sqlite").Trim().ToLowerInvariant();
        var connStr = configuration.GetConnectionString("Default")
            ?? configuration["Database:ConnectionString"]
            ?? "Data Source=markke.db";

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
