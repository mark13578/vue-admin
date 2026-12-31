using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using MarkKe.Common.Core.Domain;
using MarkKe.Common.Core.Page;
using MarkKe.Common.Exceptions;
using MarkKe.Framework.Aspect;
using MarkKe.Framework.Security;

namespace MarkKe.Dynamic.Controllers;

public abstract class DynBase : ControllerBase
{
    protected LoginUser? Me => HttpContext.Items["LoginUser"] as LoginUser;
    protected bool Has(string perm) => Me is not null && (Me.Permissions.Contains("*:*:*") || Me.Permissions.Contains(perm));
    protected void Need(string perm) { if (!Has(perm)) throw new ServiceException("沒有權限：" + perm); }
}

// ============================================================ 表單設計（設計器用）
[Authorize]
[ApiController]
[Route("dyn/form")]
public class DynFormController : DynBase
{
    private readonly DynamicDbContext _db;
    private readonly DynamicDesigner _designer;
    public DynFormController(DynamicDbContext db, DynamicDesigner designer) { _db = db; _designer = designer; }

    [RequirePermission("dyn:form:list")]
    [HttpGet("list")]
    public async Task<IActionResult> List([FromQuery] PageQuery page, [FromQuery] string? name)
    {
        var q = _db.Forms.AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(name)) q = q.Where(f => f.Code.Contains(name) || f.Name.Contains(name));
        var total = await q.LongCountAsync();
        var size = Math.Clamp(page.PageSize, 1, 200);
        var rows = await q.OrderBy(f => f.Code).Skip((Math.Max(page.PageNum, 1) - 1) * size).Take(size)
            .Select(f => new { f.FormId, f.Code, f.Name, f.Kind, f.ParentCode, f.Status, f.TableName, f.PublishTime, f.UpdateTime }).ToListAsync();
        return new OkObjectResult(new TableDataInfo(rows.Cast<object>().ToList(), total));
    }

    /// <summary>所有已發布的表單（設計明細表選主表、綁定用）。</summary>
    [RequirePermission("dyn:form:list")]
    [HttpGet("published")]
    public async Task<IActionResult> Published()
        => Ok(AjaxResult.Success("操作成功", await _db.Forms.AsNoTracking().Where(f => f.Status == "1").OrderBy(f => f.Code).Select(f => new { f.Code, f.Name, f.Kind }).ToListAsync()));

    /// <summary>可選的選單目錄（含階層名稱），表單的選單可掛在其中之一。</summary>
    [RequirePermission("dyn:form:list")]
    [HttpGet("menuDirs")]
    public async Task<IActionResult> MenuDirs([FromServices] MarkKe.Data.MarkKeDbContext core)
        => Ok(AjaxResult.Success("操作成功", await DynamicMenus.DirectoriesAsync(core, HttpContext.RequestAborted)));

    [RequirePermission("dyn:form:list")]
    [HttpGet("{id:long}")]
    public async Task<IActionResult> Get(long id)
    {
        var f = await _db.Forms.AsNoTracking().FirstOrDefaultAsync(x => x.FormId == id) ?? throw new ServiceException("表單不存在");
        return Ok(AjaxResult.Success("操作成功", new { f.FormId, f.Code, f.Name, f.Status, f.TableName, published = f.PublishedJson is not null, form = JsonSerializer.Deserialize<JsonElement>(f.DraftJson) }));
    }

    [RequirePermission("dyn:form:edit")]
    [Log(Title = "表單設計", BusinessType = BusinessType.Update)]
    [HttpPost]
    public async Task<IActionResult> Save([FromBody] JsonElement body)
    {
        var def = FormDef.Parse(body.GetRawText());
        var f = await _designer.SaveDraftAsync(def, Me?.User.UserName, HttpContext.RequestAborted);
        return Ok(AjaxResult.Success("操作成功", new { f.FormId }));
    }

    [RequirePermission("dyn:form:list")]
    [HttpPost("validate")]
    public async Task<IActionResult> Validate([FromBody] JsonElement body)
    {
        var def = FormDef.Parse(body.GetRawText());
        var existing = await _db.Forms.AsNoTracking().FirstOrDefaultAsync(x => x.Code == def.Code);
        return Ok(AjaxResult.Success("操作成功", await _designer.CheckAsync(def, existing)));
    }

    [RequirePermission("dyn:form:publish")]
    [Log(Title = "表單設計", BusinessType = BusinessType.Update)]
    [HttpPost("{id:long}/publish")]
    public async Task<IActionResult> Publish(long id) { await _designer.PublishAsync(id, HttpContext.RequestAborted); return Ok(AjaxResult.Success()); }

    [RequirePermission("dyn:form:list")]
    [HttpGet("{id:long}/export")]
    public async Task<IActionResult> Export(long id)
    {
        var f = await _db.Forms.AsNoTracking().FirstOrDefaultAsync(x => x.FormId == id) ?? throw new ServiceException("表單不存在");
        return Ok(AjaxResult.Success("操作成功", new { format = "markke-form/1", form = JsonSerializer.Deserialize<JsonElement>(f.DraftJson) }));
    }

    [RequirePermission("dyn:form:remove")]
    [Log(Title = "表單設計", BusinessType = BusinessType.Delete)]
    [HttpDelete("{id:long}")]
    public async Task<IActionResult> Remove(long id, [FromQuery] bool dropData = false) { await _designer.DeleteAsync(id, dropData, HttpContext.RequestAborted); return Ok(AjaxResult.Success()); }
}

// ============================================================ 執行期資料（通用頁面用）
[Authorize]
[ApiController]
[Route("dyn/data/{code}")]
public class DynDataController : DynBase
{
    private readonly DynamicService _svc;
    public DynDataController(DynamicService svc) => _svc = svc;

    /// <summary>頁面需要的設計：欄位、明細表、自訂按鈕。</summary>
    [HttpGet("meta")]
    public async Task<IActionResult> Meta(string code)
    {
        Need($"dyn:{code}:list");
        var p = await _svc.GetAsync(code, HttpContext.RequestAborted);
        return Ok(AjaxResult.Success("操作成功", new { form = p.Def, details = await _svc.DetailDefsAsync(code), actions = await _svc.ActionsAsync(code) }));
    }

    [HttpGet("list")]
    public async Task<IActionResult> List(string code, [FromQuery] PageQuery page, [FromQuery] string? orderBy, [FromQuery] bool isAsc = false)
    {
        Need($"dyn:{code}:list");
        var q = new ListQuery { PageNum = page.PageNum, PageSize = page.PageSize, OrderBy = orderBy, Asc = isAsc };
        foreach (var kv in Request.Query) if (kv.Key is not ("pageNum" or "pageSize" or "orderBy" or "isAsc")) q.Filters[kv.Key] = kv.Value.ToString();
        var (rows, total) = await _svc.ListAsync(code, q, HttpContext.RequestAborted);
        return new OkObjectResult(new TableDataInfo(rows.Cast<object>().ToList(), total));
    }

    [HttpGet("{id:long}")]
    public async Task<IActionResult> Get(string code, long id) { Need($"dyn:{code}:list"); return Ok(AjaxResult.Success("操作成功", await _svc.GetRowAsync(code, id, HttpContext.RequestAborted))); }

    [Log(Title = "自訂表單", BusinessType = BusinessType.Insert)]
    [HttpPost]
    public async Task<IActionResult> Add(string code, [FromBody] JsonElement body)
    {
        Need($"dyn:{code}:add");
        return Ok(AjaxResult.Success("操作成功", new { id = await _svc.SaveAsync(code, null, body, Me, HttpContext.RequestAborted) }));
    }

    [Log(Title = "自訂表單", BusinessType = BusinessType.Update)]
    [HttpPut("{id:long}")]
    public async Task<IActionResult> Edit(string code, long id, [FromBody] JsonElement body)
    {
        Need($"dyn:{code}:edit");
        await _svc.SaveAsync(code, id, body, Me, HttpContext.RequestAborted);
        return Ok(AjaxResult.Success());
    }

    [Log(Title = "自訂表單", BusinessType = BusinessType.Delete)]
    [HttpDelete("{ids}")]
    public async Task<IActionResult> Remove(string code, string ids)
    {
        Need($"dyn:{code}:remove");
        var list = ids.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(long.Parse).ToList();
        await _svc.DeleteAsync(code, list, Me, HttpContext.RequestAborted);
        return Ok(AjaxResult.Success());
    }

    private const string XlsxType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

    /// <summary>匯出目前搜尋條件下的資料（表單 POST，與其他匯出頁一致）。</summary>
    [Log(Title = "自訂表單匯出", BusinessType = BusinessType.Export)]
    [HttpPost("export")]
    public async Task<IActionResult> Export(string code)
    {
        Need($"dyn:{code}:export");
        var q = new ListQuery();
        foreach (var kv in Request.HasFormContentType ? Request.Form.AsEnumerable() : Enumerable.Empty<KeyValuePair<string, Microsoft.Extensions.Primitives.StringValues>>())
            if (kv.Key is "orderBy") q.OrderBy = kv.Value.ToString();
            else if (kv.Key is "isAsc") q.Asc = kv.Value.ToString() == "true";
            else if (kv.Key is not ("pageNum" or "pageSize") && !string.IsNullOrEmpty(kv.Value.ToString())) q.Filters[kv.Key] = kv.Value.ToString();
        return File(await _svc.ExportAsync(code, q, HttpContext.RequestAborted), XlsxType, code + ".xlsx");
    }

    [HttpPost("importTemplate")]
    public async Task<IActionResult> Template(string code)
    {
        Need($"dyn:{code}:import");
        return File(await _svc.TemplateAsync(code, HttpContext.RequestAborted), XlsxType, code + "_template.xlsx");
    }

    /// <summary>匯入 Excel。updateSupport=1 時依「唯一」欄位更新既有資料。</summary>
    [Log(Title = "自訂表單匯入", BusinessType = BusinessType.Import)]
    [HttpPost("importData")]
    public async Task<IActionResult> Import(string code, IFormFile file, [FromQuery] int updateSupport = 0)
    {
        Need($"dyn:{code}:import");
        if (file is null || file.Length == 0) throw new ServiceException("請選擇檔案");
        await using var s = file.OpenReadStream();
        var r = await _svc.ImportAsync(code, s, updateSupport == 1, Me, HttpContext.RequestAborted);
        return Ok(AjaxResult.Success(DynamicService.ImportMessage(r)));
    }

    /// <summary>這筆資料的修改紀錄（誰、何時、哪個關卡、哪個欄位、舊值與新值）。</summary>
    [HttpGet("{id:long}/changes")]
    public async Task<IActionResult> Changes(string code, long id)
    {
        Need($"dyn:{code}:list");
        return Ok(AjaxResult.Success("操作成功", await _svc.ChangesAsync(code, id, HttpContext.RequestAborted)));
    }

    /// <summary>送去簽核（表單要綁定簽核流程）。回傳簽核單號。</summary>
    [Log(Title = "自訂表單送簽", BusinessType = BusinessType.Update)]
    [HttpPost("{id:long}/submit")]
    public async Task<IActionResult> Submit(string code, long id)
    {
        Need($"dyn:{code}:submit");
        return Ok(AjaxResult.Success("操作成功", new { instanceId = await _svc.SubmitAsync(code, id, Me ?? throw new ServiceException("未登入"), HttpContext.RequestAborted) }));
    }

    [Log(Title = "自訂表單動作", BusinessType = BusinessType.Update)]
    [HttpPost("{id:long}/action/{key}")]
    public async Task<IActionResult> Action(string code, long id, string key)
    {
        Need($"dyn:{code}:action");
        return Ok(AjaxResult.Success("操作成功", await _svc.ExecuteActionAsync(code, id, key, Me, HttpContext.RequestAborted)));
    }
}

// ============================================================ 關聯欄位的選項（字典、使用者、部門）
[Authorize]
[ApiController]
[Route("dyn/ref")]
public class DynRefController : DynBase
{
    private readonly DynamicService _svc;
    public DynRefController(DynamicService svc) => _svc = svc;

    [HttpGet("dict/{type}")]
    public async Task<IActionResult> Dict(string type) => Ok(AjaxResult.Success("操作成功", await _svc.DictOptionsAsync(type, HttpContext.RequestAborted)));

    [HttpGet("user")]
    public async Task<IActionResult> Users([FromQuery] string? keyword, [FromQuery] int limit = 30) => Ok(AjaxResult.Success("操作成功", await _svc.UserOptionsAsync(keyword, limit, HttpContext.RequestAborted)));

    [HttpGet("dept")]
    public async Task<IActionResult> Dept() => Ok(AjaxResult.Success("操作成功", await _svc.DeptOptionsAsync(HttpContext.RequestAborted)));
}

// ============================================================ 簽核關卡中的表單（簽核人看與改）
[Authorize]
[ApiController]
[Route("dyn/task")]
public class DynTaskController : DynBase
{
    private readonly DynamicService _svc;
    public DynTaskController(DynamicService svc) => _svc = svc;

    /// <summary>單據明細要顯示的表單：有我的待辦就依關卡權限（可編輯），否則唯讀；隱藏欄位已拿掉。不是自訂表單送的單回傳 null。</summary>
    [HttpGet("instance/{instanceId:long}")]
    public async Task<IActionResult> InstanceForm(long instanceId)
        => Ok(AjaxResult.Success("操作成功", await _svc.InstanceFormAsync(instanceId, (Me ?? throw new ServiceException("未登入")).UserId, HttpContext.RequestAborted)));

    /// <summary>簽核人在目前關卡修改表單（只能改這一關開放的欄位）。</summary>
    [Log(Title = "簽核關卡修改表單", BusinessType = BusinessType.Update)]
    [HttpPut("{taskId:long}")]
    public async Task<IActionResult> Save(long taskId, [FromBody] JsonElement body)
    {
        await _svc.SaveTaskAsync(taskId, body, Me ?? throw new ServiceException("未登入"), HttpContext.RequestAborted);
        return Ok(AjaxResult.Success());
    }

    /// <summary>設計流程用：綁定這個流程的表單與欄位清單。</summary>
    [HttpGet("forms/{workflowCode}")]
    public async Task<IActionResult> Forms(string workflowCode)
    {
        if (!Has("wf:definition:list") && !Has("dyn:form:list")) throw new ServiceException("沒有權限");
        return Ok(AjaxResult.Success("操作成功", await _svc.FormsForWorkflowAsync(workflowCode, HttpContext.RequestAborted)));
    }
}
