using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using MarkKe.Common.Abstractions;
using MarkKe.Framework.Cache;
using MarkKe.Framework.Security;
using MarkKe.Framework.Services;
using StackExchange.Redis;

namespace MarkKe.Framework;

public static class FrameworkServiceExtensions
{
    public static IServiceCollection AddMarkKeFramework(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddMemoryCache();

        var cacheProvider = (configuration["Cache:Provider"] ?? "Memory").Trim().ToLowerInvariant();
        if (cacheProvider == "redis")
        {
            var redisConn = configuration["Cache:RedisConnection"] ?? "localhost:6379";
            services.AddSingleton<IConnectionMultiplexer>(_ => ConnectionMultiplexer.Connect(redisConn));
            services.AddSingleton<ICacheService, RedisCacheService>();
        }
        else
        {
            services.AddSingleton<ICacheService, MemoryCacheService>();
        }

        services.AddScoped<TokenService>();
        services.AddScoped<PermissionService>();
        services.AddScoped<SysLoginService>();

        services.AddAuthorization();
        services.AddAuthentication("Bearer").AddJwtBearer();

        services.AddCors(options =>
        {
            options.AddDefaultPolicy(policy =>
                policy.AllowAnyOrigin().AllowAnyHeader().AllowAnyMethod());
        });

        return services;
    }
}
