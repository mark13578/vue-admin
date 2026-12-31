using Microsoft.EntityFrameworkCore;
using MarkKe.Common.Abstractions;
using MarkKe.Common.Exceptions;
using MarkKe.Data;
using MarkKe.Data.Entities;

namespace MarkKe.Framework.Services;

/// <summary>讀取與儲存租戶的登入原則。沒有設定過的租戶使用內建預設值。</summary>
public class LoginPolicyService
{
    private readonly MarkKeDbContext _db;

    public LoginPolicyService(MarkKeDbContext db) => _db = db;

    /// <summary>目前租戶的登入原則（依這個請求的租戶範圍自動過濾）。</summary>
    public async Task<LoginPolicy> GetAsync()
    {
        var row = await _db.SysLoginPolicies.AsNoTracking().OrderBy(p => p.PolicyId).FirstOrDefaultAsync();
        return LoginPolicy.FromJson(row?.PolicyJson);
    }

    /// <summary>指定租戶的登入原則（平台管理員替其他租戶重設密碼時，要用該租戶的規則檢查）。</summary>
    public async Task<LoginPolicy> GetForTenantAsync(long tenantId)
    {
        var row = await _db.SysLoginPolicies.IgnoreQueryFilters().AsNoTracking()
            .Where(p => p.TenantId == tenantId).OrderBy(p => p.PolicyId).FirstOrDefaultAsync();
        return LoginPolicy.FromJson(row?.PolicyJson);
    }

    public async Task SaveAsync(LoginPolicy policy, string operatorName)
    {
        if (policy.Validate() is { } why) throw new ServiceException(why);

        var row = await _db.SysLoginPolicies.OrderBy(p => p.PolicyId).FirstOrDefaultAsync();
        var now = DateTime.UtcNow;
        if (row is null)
            _db.SysLoginPolicies.Add(new SysLoginPolicy { PolicyJson = policy.ToJson(), CreateBy = operatorName, CreateTime = now });
        else
        {
            row.PolicyJson = policy.ToJson();
            row.UpdateBy = operatorName;
            row.UpdateTime = now;
        }
        await _db.SaveChangesAsync();
    }

    /// <summary>密碼不符合規則就丟出 <see cref="ServiceException"/>（訊息可直接顯示給使用者）。</summary>
    public static void EnsurePasswordValid(LoginPolicy policy, string? password)
    {
        if (policy.CheckPassword(password) is { } why) throw new ServiceException(why);
    }
}
