using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using MarkKe.Data;

namespace MarkKe.Notify;

public class NotifierService : INotifier
{
    private readonly NotifyDbContext _db;
    private readonly MarkKeDbContext _core;
    private readonly IReadOnlyDictionary<string, INotifyChannel> _channels;
    private readonly ILogger<NotifierService> _logger;

    public NotifierService(NotifyDbContext db, MarkKeDbContext core, IEnumerable<INotifyChannel> channels, ILogger<NotifierService> logger)
    {
        _db = db;
        _core = core;
        _channels = channels.ToDictionary(c => c.Type);
        _logger = logger;
    }

    // ------------------------------------------------------------ 觸發事件
    public async Task<NotifyResult> PublishAsync(string eventCode, IReadOnlyDictionary<string, string>? parameters = null,
        IEnumerable<NotifyRecipient>? callerRecipients = null, CancellationToken ct = default)
    {
        var result = new NotifyResult();
        var rules = await _db.Rules.AsNoTracking().Where(r => r.EventCode == eventCode && r.Enabled).ToListAsync(ct);
        var caller = callerRecipients?.ToList() ?? [];
        foreach (var rule in rules)
        {
            var template = await _db.Templates.AsNoTracking().FirstOrDefaultAsync(t => t.TemplateCode == rule.TemplateCode && t.Status == "0", ct);
            if (template is null)
            {
                _logger.LogWarning("通知規則「{Rule}」的範本 {Code} 不存在或已停用，略過", rule.RuleName, rule.TemplateCode);
                continue;
            }
            var recipients = await ResolveRecipientsAsync(rule.RecipientsJson, parameters, caller, ct);
            var channels = rule.Channels.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
            var r = await SendCoreAsync(BuildRequest(template, recipients, parameters, channels, eventCode), ct);
            result.Deliveries.AddRange(r.Deliveries);
        }
        return result;
    }

    public async Task<NotifyResult> SendTemplateAsync(string templateCode, IEnumerable<NotifyRecipient> recipients,
        IReadOnlyDictionary<string, string>? parameters = null, IEnumerable<string>? channels = null, CancellationToken ct = default)
    {
        var template = await _db.Templates.AsNoTracking().FirstOrDefaultAsync(t => t.TemplateCode == templateCode, ct)
            ?? throw new InvalidOperationException($"找不到通知範本 {templateCode}");
        if (template.Status != "0") throw new InvalidOperationException($"通知範本 {templateCode} 已停用");
        return await SendCoreAsync(BuildRequest(template, recipients.ToList(), parameters, channels?.ToList(), null), ct);
    }

    public Task<NotifyResult> SendAsync(NotifyRequest request, CancellationToken ct = default) => SendCoreAsync(request, ct);

    private static NotifyRequest BuildRequest(NotifyTemplate t, IReadOnlyList<NotifyRecipient> recipients,
        IReadOnlyDictionary<string, string>? p, IReadOnlyList<string>? channels, string? eventCode)
    {
        IReadOnlyDictionary<string, string>? fields = null;
        if (!string.IsNullOrWhiteSpace(t.WeChatFieldsJson))
        {
            try
            {
                var obj = JsonNode.Parse(t.WeChatFieldsJson) as JsonObject;
                fields = obj?.ToDictionary(kv => kv.Key, kv => TemplateRenderer.Render(kv.Value?.ToString(), p));
            }
            catch (JsonException) { /* 欄位對應格式錯誤：改用預設欄位 */ }
        }
        return new NotifyRequest
        {
            Recipients = recipients, Channels = channels, EventCode = eventCode, TemplateCode = t.TemplateCode,
            Title = TemplateRenderer.Render(t.TitleTpl, p), Content = TemplateRenderer.Render(t.ContentTpl, p),
            Link = string.IsNullOrWhiteSpace(t.LinkTpl) ? null : TemplateRenderer.Render(t.LinkTpl, p),
            WeChatTemplateId = t.WeChatTemplateId, WeChatFields = fields
        };
    }

    // ------------------------------------------------------------ 收件對象
    private async Task<List<NotifyRecipient>> ResolveRecipientsAsync(string recipientsJson, IReadOnlyDictionary<string, string>? p,
        List<NotifyRecipient> caller, CancellationToken ct)
    {
        var result = new List<NotifyRecipient>();
        JsonArray? items = null;
        try { items = JsonNode.Parse(string.IsNullOrWhiteSpace(recipientsJson) ? "[]" : recipientsJson) as JsonArray; }
        catch (JsonException) { }
        foreach (var item in items ?? [])
        {
            var type = item?["type"]?.ToString();
            var value = item?["value"]?.ToString() ?? "";
            switch (type)
            {
                case "user" when long.TryParse(value, out var uid):
                    result.Add(NotifyRecipient.User(uid));
                    break;
                case "role" when long.TryParse(value, out var rid):
                    var ids = await (from ur in _core.SysUserRoles
                                     join u in _core.SysUsers on ur.UserId equals u.UserId
                                     where ur.RoleId == rid && u.DelFlag == "0" && u.Status == "0"
                                     select u.UserId).ToListAsync(ct);
                    result.AddRange(ids.Select(NotifyRecipient.User));
                    break;
                case "param" when p is not null && p.TryGetValue(value, out var s):
                    // 參數值可以是一個或多個使用者編號（逗號分隔）
                    foreach (var part in s.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                        if (long.TryParse(part, out var pid)) result.Add(NotifyRecipient.User(pid));
                    break;
                case "caller":
                    result.AddRange(caller);
                    break;
            }
        }
        // 同一個使用者只發一次
        return result.GroupBy(r => r.UserId is not null ? "u" + r.UserId : "e" + r.Email?.ToLowerInvariant()).Select(g => g.First()).ToList();
    }

    // ------------------------------------------------------------ 發送
    private async Task<NotifyResult> SendCoreAsync(NotifyRequest req, CancellationToken ct)
    {
        var result = new NotifyResult();
        var configs = await _db.Channels.AsNoTracking().ToDictionaryAsync(c => c.ChannelType, ct);
        var wanted = (req.Channels is { Count: > 0 } ? req.Channels : configs.Values.Where(c => c.Enabled).Select(c => c.ChannelType)).Distinct().ToList();

        var userIds = req.Recipients.Where(r => r.UserId is not null).Select(r => r.UserId!.Value).Distinct().ToList();
        var users = await _core.SysUsers.AsNoTracking().Where(u => userIds.Contains(u.UserId)).ToDictionaryAsync(u => u.UserId, ct);
        var bindings = await _db.Bindings.AsNoTracking().Where(b => userIds.Contains(b.UserId)).ToListAsync(ct);

        foreach (var channelType in wanted)
        {
            foreach (var r in req.Recipients)
            {
                var label = r.Label ?? (r.UserId is not null && users.TryGetValue(r.UserId.Value, out var u) ? u.UserName : r.Email) ?? "";
                void Record(string status, string? error, string address)
                {
                    result.Deliveries.Add(new NotifyDelivery(channelType, label, status, error));
                    _db.Logs.Add(new NotifyLog
                    {
                        ChannelType = channelType, Recipient = Cut(string.IsNullOrEmpty(address) ? label : $"{label} <{address}>", 200), UserId = r.UserId, EventCode = req.EventCode, TemplateCode = req.TemplateCode,
                        Title = Cut(req.Title, 200), Content = Cut(req.Content, 2000), Status = status, Error = error is null ? null : Cut(error, 500)
                    });
                }

                if (!_channels.TryGetValue(channelType, out var channel)) { Record("skipped", "不支援的通道", ""); continue; }
                if (!configs.TryGetValue(channelType, out var cfg) || (!cfg.Enabled && !req.IgnoreEnabled)) { Record("skipped", "通道未啟用", ""); continue; }

                var address = channelType switch
                {
                    NotifyChannels.Email => r.Email ?? (r.UserId is not null && users.TryGetValue(r.UserId.Value, out var eu) ? eu.Email : null),
                    NotifyChannels.InApp => r.UserId?.ToString(),
                    _ => bindings.FirstOrDefault(b => b.UserId == r.UserId && b.ChannelType == channelType)?.ExternalId
                };
                if (string.IsNullOrWhiteSpace(address))
                {
                    Record("skipped", channelType switch
                    {
                        NotifyChannels.Email => "沒有電子郵件地址",
                        NotifyChannels.InApp => "站內信需要指定系統使用者",
                        _ => "使用者尚未綁定"
                    }, "");
                    continue;
                }

                try
                {
                    await channel.SendAsync(new ChannelSendContext
                    {
                        Config = ChannelConfig.Parse(cfg.ConfigJson), TenantId = _db.CurrentTenantId, Address = address, UserId = r.UserId,
                        Title = req.Title, Content = req.Content, Link = req.Link, WeChatTemplateId = req.WeChatTemplateId, WeChatFields = req.WeChatFields
                    }, ct);
                    Record("success", null, channelType == NotifyChannels.InApp ? "" : address);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    _logger.LogWarning(ex, "通知發送失敗：{Channel} → {Recipient}", channelType, label);
                    Record("failed", ex.Message, channelType == NotifyChannels.InApp ? "" : address);
                }
            }
        }
        try { await _db.SaveChangesAsync(ct); }
        catch (Exception ex) { _logger.LogError(ex, "寫入通知發送紀錄失敗"); }
        return result;
    }

    private static string Cut(string s, int max) => s.Length > max ? s[..max] : s;
}
