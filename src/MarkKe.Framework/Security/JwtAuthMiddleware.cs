using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Extensions.Configuration;
using MarkKe.Common.Abstractions;
using MarkKe.Common.Core.Domain;
using MarkKe.Common.Utils;

namespace MarkKe.Framework.Security;

public class JwtAuthMiddleware
{
    private readonly RequestDelegate _next;
    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web);

    public JwtAuthMiddleware(RequestDelegate next) => _next = next;

    public async Task InvokeAsync(HttpContext context, TokenService tokenService, ITenantContext tenantContext,
        ITenantProvider tenantProvider, IConfiguration config)
    {
        var loginUser = await tokenService.GetLoginUserAsync(context);

        if (loginUser is not null)
        {
            // 之後這個請求的所有資料庫查詢都限定在 token 所屬的租戶
            if (tenantContext is TenantContext writable) writable.Use(loginUser.TenantId);

            // 啟用多租戶時，租戶被停用或到期，既有的登入也立即失效（租戶資訊有短暫快取）
            var enabled = config.GetValue("Tenant:Enabled", false);
            if (enabled)
            {
                var tenant = await tenantProvider.FindByIdAsync(loginUser.TenantId);
                if (tenant is null || !tenant.IsUsable(DateTime.UtcNow)) loginUser = null;
            }

            // 平台超級管理員進入其他租戶：只有在多租戶啟用、本人是平台超級管理員、目標租戶可用時才生效；
            // 目標租戶被停用或刪除就自動回到自己的租戶，不會把管理員鎖在外面
            if (loginUser is { ActingTenantId: { } acting } && tenantContext is TenantContext ctx)
            {
                var valid = enabled && acting != loginUser.TenantId
                            && SecurityUtils.IsAdmin(loginUser.UserId)
                            && loginUser.TenantId == TenantConstants.DefaultTenantId
                            && (await tenantProvider.FindByIdAsync(acting))?.IsUsable(DateTime.UtcNow) == true;
                if (valid) ctx.Act(acting);
                else
                {
                    loginUser.ActingTenantId = null;
                    await tokenService.RefreshTokenAsync(loginUser);
                }
            }
        }

        if (loginUser is not null)
        {
            await tokenService.VerifyTokenAsync(loginUser);
            context.Items["LoginUser"] = loginUser;
            var identity = new ClaimsIdentity(new[]
            {
                new Claim(ClaimTypes.NameIdentifier, loginUser.UserId.ToString()),
                new Claim(ClaimTypes.Name, loginUser.User.UserName)
            }, "Bearer");
            context.User = new ClaimsPrincipal(identity);
        }

        var endpoint = context.GetEndpoint();
        bool requiresAuth = endpoint?.Metadata.GetMetadata<IAuthorizeData>() is not null
                            && endpoint?.Metadata.GetMetadata<IAllowAnonymous>() is null;

        if (requiresAuth && loginUser is null)
        {
            context.Response.StatusCode = 200;
            context.Response.ContentType = "application/json; charset=utf-8";
            var msg = $"請求存取：{context.Request.Path}，認證失敗，無法存取系統資源";
            await context.Response.WriteAsync(JsonSerializer.Serialize(AjaxResult.Error(401, msg), JsonOpts));
            return;
        }

        // 登入原則要求先改密碼（初始密碼或已過期）：改完之前只放行改密碼需要的幾個 API，其餘一律擋下
        if (requiresAuth && loginUser is { PwdChangeRequired: true } && !IsAllowedWhilePasswordChangePending(context.Request.Path))
        {
            context.Response.StatusCode = 200;
            context.Response.ContentType = "application/json; charset=utf-8";
            var blocked = AjaxResult.Error(461, "您的密碼需要先修改才能繼續使用系統，請到「個人中心 > 修改密碼」更新密碼");
            blocked["pwdChangeRequired"] = true;
            await context.Response.WriteAsync(JsonSerializer.Serialize(blocked, JsonOpts));
            return;
        }

        await _next(context);
    }

    /// <summary>必須先改密碼時仍可使用的路徑：取得自己的資訊與選單（前端才能顯示畫面）、登出、個人資料與改密碼。</summary>
    private static bool IsAllowedWhilePasswordChangePending(PathString path)
        => path.StartsWithSegments("/getInfo") || path.StartsWithSegments("/getRouters")
           || path.StartsWithSegments("/logout") || path.StartsWithSegments("/system/user/profile");
}

[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = true)]
public class RequirePermissionAttribute : Attribute, IAsyncActionFilter
{
    public string Permission { get; }

    public RequirePermissionAttribute(string permission) => Permission = permission;

    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        var loginUser = context.HttpContext.Items["LoginUser"] as LoginUser;
        if (!PermissionService.HasPermission(loginUser, Permission))
        {
            context.Result = new JsonResult(AjaxResult.Error(403, "沒有權限，請聯絡管理員授權"));
            return;
        }
        await next();
    }
}
