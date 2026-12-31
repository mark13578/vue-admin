using Microsoft.EntityFrameworkCore;
using MarkKe.Common.Core.Page;
using MarkKe.Common.Exceptions;

namespace MarkKe.Sample.Crm;

public class CustomerQuery
{
    public string? CustomerName { get; set; }
    public string? Phone { get; set; }
    public string? Status { get; set; }
}

public class CustomerService
{
    private readonly CrmDbContext _db;
    public CustomerService(CrmDbContext db) => _db = db;

    public async Task<TableDataInfo> ListAsync(CustomerQuery q, PageQuery page)
    {
        var query = _db.Customers.AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(q.CustomerName)) query = query.Where(c => c.CustomerName.Contains(q.CustomerName));
        if (!string.IsNullOrWhiteSpace(q.Phone)) query = query.Where(c => c.Phone != null && c.Phone.Contains(q.Phone));
        if (!string.IsNullOrWhiteSpace(q.Status)) query = query.Where(c => c.Status == q.Status);

        var total = await query.LongCountAsync();
        var rows = await query.OrderByDescending(c => c.CustomerId)
            .Skip((Math.Max(page.PageNum, 1) - 1) * page.PageSize).Take(page.PageSize).ToListAsync();
        return new TableDataInfo(rows, total);
    }

    public Task<CrmCustomer?> GetAsync(long id) => _db.Customers.AsNoTracking().FirstOrDefaultAsync(c => c.CustomerId == id);

    public async Task AddAsync(CrmCustomer input, string operatorName)
    {
        await EnsureValidAsync(input);
        input.CustomerId = 0;
        input.TenantId = _db.CurrentTenantId;             // 一定要設：資料屬於目前租戶
        input.CreateBy = operatorName;
        input.CreateTime = DateTime.UtcNow;
        _db.Customers.Add(input);
        await _db.SaveChangesAsync();
    }

    public async Task UpdateAsync(CrmCustomer input, string operatorName)
    {
        await EnsureValidAsync(input);
        var row = await _db.Customers.FirstOrDefaultAsync(c => c.CustomerId == input.CustomerId)   // 查詢過濾器：別的租戶的客戶查不到
                  ?? throw new ServiceException("客戶不存在");
        row.CustomerName = input.CustomerName.Trim();
        row.Phone = input.Phone; row.Email = input.Email; row.Status = input.Status; row.Remark = input.Remark;
        row.UpdateBy = operatorName; row.UpdateTime = DateTime.UtcNow;
        await _db.SaveChangesAsync();
    }

    public Task<int> RemoveAsync(long[] ids) => _db.Customers.Where(c => ids.Contains(c.CustomerId)).ExecuteDeleteAsync();

    private async Task EnsureValidAsync(CrmCustomer c)
    {
        if (string.IsNullOrWhiteSpace(c.CustomerName)) throw new ServiceException("客戶名稱不能為空");
        c.CustomerName = c.CustomerName.Trim();
        if (c.Status is not ("0" or "1")) throw new ServiceException("狀態只能是 0（正常）或 1（停用）");
        var name = c.CustomerName;
        if (await _db.Customers.AnyAsync(x => x.CustomerName == name && x.CustomerId != c.CustomerId))
            throw new ServiceException($"客戶「{name}」已存在");
    }
}
