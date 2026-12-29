using Microsoft.Extensions.DependencyInjection;
using MarkKe.System.Services;

namespace MarkKe.System;

public static class SystemServiceExtensions
{
    public static IServiceCollection AddMarkKeSystem(this IServiceCollection services)
    {
        services.AddScoped<SysMenuService>();
        services.AddScoped<SysDeptService>();
        services.AddScoped<SysUserService>();
        services.AddScoped<SysRoleService>();
        services.AddScoped<SysPostService>();
        services.AddScoped<SysDictService>();
        services.AddScoped<SysConfigService>();
        services.AddScoped<SysNoticeService>();
        services.AddScoped<SysLogService>();
        services.AddScoped<SysOnlineService>();
        services.AddScoped<SysTenantService>();
        return services;
    }
}
