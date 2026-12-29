using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using MarkKe.Common.Core.Domain;
using MarkKe.Common.Exceptions;

namespace MarkKe.Framework.Middleware;

public class GlobalExceptionMiddleware
{
    private readonly RequestDelegate _next;
    private readonly ILogger<GlobalExceptionMiddleware> _logger;
    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web);

    public GlobalExceptionMiddleware(RequestDelegate next, ILogger<GlobalExceptionMiddleware> logger)
    {
        _next = next;
        _logger = logger;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        try
        {
            await _next(context);
        }
        catch (ServiceException ex)
        {
            _logger.LogWarning(ex, "業務例外: {Message}", ex.Message);
            await WriteAjaxAsync(context, AjaxResult.Error(ex.Code, ex.Message));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "系統未處理例外: {Path}", context.Request.Path);
            await WriteAjaxAsync(context, AjaxResult.Error(500, ex.Message));
        }
    }

    private static async Task WriteAjaxAsync(HttpContext context, AjaxResult result)
    {
        if (context.Response.HasStarted) return;
        context.Response.StatusCode = 200;
        context.Response.ContentType = "application/json; charset=utf-8";
        await context.Response.WriteAsync(JsonSerializer.Serialize(result, JsonOpts));
    }
}
