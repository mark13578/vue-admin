using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MarkKe.Common.Core.Domain;
using MarkKe.Common.Core.Page;
using MarkKe.Framework.Aspect;
using MarkKe.Framework.Security;

namespace MarkKe.Sample.Crm;

[Authorize]
[ApiController]
[Route("crm/customer")]
public class CustomerController : ControllerBase
{
    private readonly CustomerService _service;
    public CustomerController(CustomerService service) => _service = service;

    private string CurrentUserName => (HttpContext.Items["LoginUser"] as LoginUser)?.User.UserName ?? "unknown";

    [RequirePermission("crm:customer:list")]
    [HttpGet("list")]
    public async Task<IActionResult> List([FromQuery] CustomerQuery query, [FromQuery] PageQuery page)
        => Ok(await _service.ListAsync(query, page));

    [RequirePermission("crm:customer:query")]
    [HttpGet("{id:long}")]
    public async Task<IActionResult> Get(long id) => Ok(AjaxResult.Success(await _service.GetAsync(id)));

    [RequirePermission("crm:customer:add")]
    [Log(Title = "客戶管理", BusinessType = BusinessType.Insert)]
    [HttpPost]
    public async Task<IActionResult> Add([FromBody] CrmCustomer customer)
    {
        await _service.AddAsync(customer, CurrentUserName);     // 驗證失敗丟 ServiceException，框架會轉成錯誤訊息
        return Ok(AjaxResult.Success());
    }

    [RequirePermission("crm:customer:edit")]
    [Log(Title = "客戶管理", BusinessType = BusinessType.Update)]
    [HttpPut]
    public async Task<IActionResult> Edit([FromBody] CrmCustomer customer)
    {
        await _service.UpdateAsync(customer, CurrentUserName);
        return Ok(AjaxResult.Success());
    }

    [RequirePermission("crm:customer:remove")]
    [Log(Title = "客戶管理", BusinessType = BusinessType.Delete)]
    [HttpDelete("{ids}")]
    public async Task<IActionResult> Remove(string ids)
    {
        await _service.RemoveAsync(ids.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(long.Parse).ToArray());
        return Ok(AjaxResult.Success());
    }
}
