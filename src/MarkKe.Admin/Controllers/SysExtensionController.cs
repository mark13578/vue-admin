using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MarkKe.Common.Core.Domain;
using MarkKe.Framework.Extensions;
using MarkKe.Framework.Security;

namespace MarkKe.Admin.Controllers;

/// <summary>已載入的擴充模組清單（平台層級，與伺服器監控同權限）。</summary>
[Authorize]
[ApiController]
[Route("system/extension")]
public class SysExtensionController : ControllerBase
{
    private readonly IReadOnlyList<ExtensionInfo> _extensions;
    public SysExtensionController(IReadOnlyList<ExtensionInfo> extensions) => _extensions = extensions;

    [RequirePermission("monitor:server:list")]
    [HttpGet("list")]
    public IActionResult List()
    {
        var ajax = AjaxResult.Success();
        ajax["data"] = _extensions.Select(e => new { e.Name, e.Version, file = Path.GetFileName(e.File), loaded = e.Error is null, e.Error });
        return Ok(ajax);
    }
}
