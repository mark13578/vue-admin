using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using MarkKe.Admin.Monitoring;
using MarkKe.Common.Core.Domain;
using MarkKe.Framework.Security;

namespace MarkKe.Admin.Controllers;

/// <summary>
/// 給後台「健康狀態」頁用：需登入與權限，永遠回 200（健康與否放在 data.status），
/// 這樣前端不會把「某項不健康」誤當成請求失敗。對外探測請用免登入的 GET /health。
/// </summary>
[Authorize]
[ApiController]
[Route("monitor/health")]
public class HealthController(HealthCheckService health) : ControllerBase
{
    [RequirePermission("monitor:health:list")]
    [HttpGet]
    public async Task<IActionResult> Get(CancellationToken ct)
        => Ok(AjaxResult.Success(HealthEndpoint.ToDto(await health.CheckHealthAsync(ct))));
}
