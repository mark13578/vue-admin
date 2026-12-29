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
            var paramJson = MaskSensitive(JsonSerializer.Serialize(context.ActionArguments));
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

    private static readonly System.Text.RegularExpressions.Regex SensitiveKey =
        new("pass(word)?|pwd|secret|token", System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.Compiled);

    /// <summary>操作日誌不可記下密碼：欄位名稱含 password / pwd / secret / token 的值一律改成 ******。</summary>
    public static string MaskSensitive(string json)
    {
        try
        {
            var node = System.Text.Json.Nodes.JsonNode.Parse(json);
            Mask(node);
            return node?.ToJsonString() ?? json;
        }
        catch (JsonException)
        {
            return "(參數無法解析，已略過)";   // 寧可不記，也不要記下可能含密碼的原文
        }
    }

    private static void Mask(System.Text.Json.Nodes.JsonNode? node)
    {
        if (node is System.Text.Json.Nodes.JsonObject obj)
        {
            foreach (var key in obj.Select(kv => kv.Key).ToList())
            {
                if (SensitiveKey.IsMatch(key) && obj[key] is not null) obj[key] = "******";
                else Mask(obj[key]);
            }
        }
        else if (node is System.Text.Json.Nodes.JsonArray arr)
        {
            foreach (var item in arr) Mask(item);
        }
    }
}
