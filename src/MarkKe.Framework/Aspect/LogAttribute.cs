using System.Diagnostics;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Extensions.DependencyInjection;
using MarkKe.Data;
using MarkKe.Data.Entities;
using MarkKe.Framework.Security;

namespace MarkKe.Framework.Aspect;

public enum BusinessType
{
    Other = 0,
    Insert = 1,
    Update = 2,
    Delete = 3,
    Grant = 4,
    Export = 5,
    Import = 6,
    Force = 7,
    GenCode = 8,
    Clean = 9
}

[AttributeUsage(AttributeTargets.Method)]
public class LogAttribute : Attribute, IAsyncActionFilter
{
    public string Title { get; set; } = string.Empty;
    public BusinessType BusinessType { get; set; } = BusinessType.Other;

    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        var sw = Stopwatch.StartNew();
        var executed = await next();
        sw.Stop();

        try
        {
            var db = context.HttpContext.RequestServices.GetService<MarkKeDbContext>();
            if (db is null) return;

            var loginUser = context.HttpContext.Items["LoginUser"] as LoginUser;
            var req = context.HttpContext.Request;
            var paramJson = JsonSerializer.Serialize(context.ActionArguments);
            if (paramJson.Length > 1950) paramJson = paramJson[..1950];

            var operLog = new SysOperLog
            {
                Title = Title,
                BusinessType = (int)BusinessType,
                Method = $"{context.Controller.GetType().Name}.{context.ActionDescriptor.DisplayName}",
                RequestMethod = req.Method,
                OperatorType = 1,
                OperName = loginUser?.User.UserName ?? string.Empty,
                DeptName = loginUser?.User.Dept?.DeptName ?? string.Empty,
                OperUrl = req.Path.Value ?? string.Empty,
                OperIp = context.HttpContext.Connection.RemoteIpAddress?.ToString() ?? "127.0.0.1",
                OperLocation = "內網IP",
                OperParam = paramJson,
                JsonResult = string.Empty,
                Status = executed.Exception is null ? 0 : 1,
                ErrorMsg = executed.Exception?.Message ?? string.Empty,
                OperTime = DateTime.UtcNow,
                CostTime = sw.ElapsedMilliseconds
            };
            if (operLog.Method.Length > 195) operLog.Method = operLog.Method[..195];
            if (operLog.ErrorMsg.Length > 1950) operLog.ErrorMsg = operLog.ErrorMsg[..1950];

            db.SysOperLogs.Add(operLog);
            await db.SaveChangesAsync();
        }
        catch
        {
            // 日誌寫入失敗不影響主業務流程
        }
    }
}
