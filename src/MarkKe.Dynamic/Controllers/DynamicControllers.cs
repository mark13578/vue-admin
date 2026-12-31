using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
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
