using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using MarkKe.Common.Abstractions;

namespace MarkKe.Notify;

/// <summary>
/// LINE／微信帳號綁定：使用者在個人中心產生綁定碼，把它傳給公司的 LINE 官方帳號或微信公眾號，
/// webhook 收到後就把該 LINE／微信帳號綁到這位使用者，之後才能指名發送通知給他。
/// </summary>
public class BindingService
{
    private static readonly TimeSpan CodeTtl = TimeSpan.FromMinutes(10);
    private readonly NotifyDbContext _db;
    private readonly ICacheService _cache;

    public BindingService(NotifyDbContext db, ICacheService cache) { _db = db; _cache = cache; }

    private static string CodeKey(long tenantId, string channel, string code) => $"notify:bind:{tenantId}:{channel}:{code}";

    public async Task<string> CreateCodeAsync(string channel, long userId)
    {
        if (channel is not (NotifyChannels.Line or NotifyChannels.WeChat)) throw new ArgumentException("只有 LINE 與微信需要綁定");
        // 6 位數字；同一租戶同通道已有人用的碼不重複
        for (var i = 0; i < 10; i++)
        {
            var code = RandomNumberGenerator.GetInt32(100000, 1000000).ToString();
            var key = CodeKey(_db.CurrentTenantId, channel, code);
            if (await _cache.ExistsAsync(key)) continue;
            await _cache.SetAsync(key, userId, CodeTtl);
            return code;
        }
        throw new InvalidOperationException("暫時無法產生綁定碼，請稍後再試");
    }

    /// <summary>用綁定碼完成綁定；碼不存在或過期回傳 null，成功回傳被綁定的使用者編號。</summary>
    public async Task<long?> TryBindAsync(string channel, string code, string externalId)
    {
        code = code.Trim();
        if (code.Length != 6 || !code.All(char.IsAsciiDigit)) return null;
        var key = CodeKey(_db.CurrentTenantId, channel, code);
        var userId = await _cache.GetAsync<long?>(key);
        if (userId is null) return null;
        await _cache.RemoveAsync(key);                        // 一次性

        // 這個外部帳號只能綁一位使用者；這位使用者在這個通道也只留一個綁定
        var old = await _db.Bindings.Where(b => b.ChannelType == channel && (b.ExternalId == externalId || b.UserId == userId)).ToListAsync();
        _db.Bindings.RemoveRange(old);
        _db.Bindings.Add(new NotifyBinding { UserId = userId.Value, ChannelType = channel, ExternalId = externalId });
        await _db.SaveChangesAsync();
        return userId;
    }

    public Task<List<NotifyBinding>> ListAsync(long userId) => _db.Bindings.AsNoTracking().Where(b => b.UserId == userId).ToListAsync();

    public async Task UnbindAsync(string channel, long userId)
        => await _db.Bindings.Where(b => b.ChannelType == channel && b.UserId == userId).ExecuteDeleteAsync();
}
