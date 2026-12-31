using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using MarkKe.Common.Abstractions;
using MarkKe.Common.Core.Domain;
using MarkKe.Common.Core.Page;
using MarkKe.Common.Exceptions;
using MarkKe.Framework.Aspect;
using MarkKe.Framework.Security;

namespace MarkKe.Notify.Controllers;

public abstract class NotifyControllerBase : ControllerBase
{
    protected LoginUser? Me => HttpContext.Items["LoginUser"] as LoginUser;
    protected long MyUserId => Me?.UserId ?? throw new ServiceException("未登入");
    protected string MyName => Me?.User.UserName ?? "unknown";

    protected static IActionResult Page<T>(IEnumerable<T> rows, long total) where T : notnull
        => new OkObjectResult(new TableDataInfo(rows.Cast<object>().ToList(), total));

    protected static int Skip(PageQuery p) => (Math.Max(p.PageNum, 1) - 1) * Math.Clamp(p.PageSize, 1, 200);
    protected static int Take(PageQuery p) => Math.Clamp(p.PageSize, 1, 200);
}

// ============================================================ 通道設定
[Authorize]
[ApiController]
[Route("notify/channel")]
public class NotifyChannelController : NotifyControllerBase
{
    private readonly NotifyDbContext _db;
    private readonly INotifier _notifier;
    private readonly ITenantProvider _tenants;

    public NotifyChannelController(NotifyDbContext db, INotifier notifier, ITenantProvider tenants) { _db = db; _notifier = notifier; _tenants = tenants; }

    private static readonly Dictionary<string, string> Webhook = new()
    {
        [NotifyChannels.Line] = "/notify/webhook/line/{tenantCode}",
        [NotifyChannels.WeChat] = "/notify/webhook/wechat/{tenantCode}",
    };

    [RequirePermission("notify:channel:query")]
    [HttpGet("list")]
    public async Task<IActionResult> List()
    {
        var rows = await _db.Channels.AsNoTracking().ToDictionaryAsync(c => c.ChannelType);
        var tenant = await _tenants.FindByIdAsync(_db.CurrentTenantId);
        var data = NotifyChannels.All.Select(type =>
        {
            rows.TryGetValue(type, out var row);
            var cfg = ChannelConfig.Parse(row?.ConfigJson);
            var config = new Dictionary<string, string>();
            foreach (var (key, secret) in ChannelConfig.Fields[type])
            {
                var v = ChannelConfig.Get(cfg, key);
                config[key] = secret && v != "" ? ChannelConfig.Mask : v;
            }
            return new
            {
                channelType = type, name = NotifyChannels.DisplayName(type), enabled = row?.Enabled ?? false, config,
                fields = ChannelConfig.Fields[type].Select(f => new { key = f.Key, secret = f.Secret }),
                webhook = Webhook.TryGetValue(type, out var w) ? w.Replace("{tenantCode}", tenant?.TenantCode ?? TenantConstants.DefaultTenantCode) : null
            };
        });
        var ajax = AjaxResult.Success();
        ajax["data"] = data;
        return Ok(ajax);
    }

    public class ChannelSave
    {
        public bool Enabled { get; set; }
        public Dictionary<string, string?>? Config { get; set; }
    }

    [RequirePermission("notify:channel:edit")]
    [Log(Title = "通知通道", BusinessType = BusinessType.Update)]
    [HttpPut("{type}")]
    public async Task<IActionResult> Save(string type, [FromBody] ChannelSave body)
    {
        if (!NotifyChannels.IsValid(type)) throw new ServiceException("不支援的通道");
        var row = await _db.Channels.FirstOrDefaultAsync(c => c.ChannelType == type);
        var cfg = ChannelConfig.Parse(row?.ConfigJson);
        foreach (var (key, secret) in ChannelConfig.Fields[type])
        {
            if (body.Config is null || !body.Config.TryGetValue(key, out var v)) continue;
            if (secret && (string.IsNullOrEmpty(v) || v == ChannelConfig.Mask)) continue;    // 機密欄位留空或維持遮蔽 = 沿用原值
            cfg[key] = (v ?? "").Trim();
        }
        if (type == NotifyChannels.Email)
        {
            var port = ChannelConfig.Get(cfg, "port");
            if (port != "" && (!int.TryParse(port, out var p) || p is < 1 or > 65535)) throw new ServiceException("SMTP 連接埠必須是 1 到 65535 的數字");
        }
        if (body.Enabled)
        {
            var missing = type switch
            {
                NotifyChannels.Email => ChannelConfig.Get(cfg, "host") == "" ? "SMTP 伺服器" : null,
                NotifyChannels.Line => ChannelConfig.Get(cfg, "channelAccessToken") == "" ? "Channel access token" : null,
                NotifyChannels.WeChat => ChannelConfig.Get(cfg, "appId") == "" || ChannelConfig.Get(cfg, "appSecret") == "" ? "AppID 與 AppSecret" : null,
                _ => null
            };
            if (missing is not null) throw new ServiceException($"啟用前請先填寫：{missing}");
        }
        if (row is null) { row = new NotifyChannel { ChannelType = type, CreateBy = MyName }; _db.Channels.Add(row); }
        row.Enabled = body.Enabled;
        row.ConfigJson = cfg.ToJsonString();
        row.UpdateBy = MyName;
        await _db.SaveChangesAsync();
        return Ok(AjaxResult.Success());
    }

    /// <summary>發一則測試通知給目前登入的人（即使通道還沒啟用也會發，方便先測試再啟用）。</summary>
    [RequirePermission("notify:channel:edit")]
    [HttpPost("{type}/test")]
    public async Task<IActionResult> Test(string type)
    {
        if (!NotifyChannels.IsValid(type)) throw new ServiceException("不支援的通道");
        var result = await _notifier.SendAsync(new NotifyRequest
        {
            Recipients = [NotifyRecipient.User(MyUserId)], Channels = [type], IgnoreEnabled = true, EventCode = "notify.test",
            Title = "測試通知", Content = "這是一則來自 MarkKe 的測試通知，收到表示 " + NotifyChannels.DisplayName(type) + " 通道設定正確。"
        });
        var d = result.Deliveries.FirstOrDefault();
        return Ok(d is { Status: "success" } ? AjaxResult.Success("已發送，請到 " + NotifyChannels.DisplayName(type) + " 確認")
                                             : AjaxResult.Error(d is null ? "沒有發送" : $"{(d.Status == "skipped" ? "未發送" : "發送失敗")}：{d.Error}"));
    }
}

// ============================================================ 通知範本
[Authorize]
[ApiController]
[Route("notify/template")]
public partial class NotifyTemplateController : NotifyControllerBase
{
    [GeneratedRegex("^[A-Za-z0-9][A-Za-z0-9._-]{0,63}$")]
    private static partial Regex CodePattern();

    private readonly NotifyDbContext _db;
    public NotifyTemplateController(NotifyDbContext db) => _db = db;

    public class TemplateQuery { public string? TemplateCode { get; set; } public string? TemplateName { get; set; } public string? Status { get; set; } }

    [RequirePermission("notify:template:list")]
    [HttpGet("list")]
    public async Task<IActionResult> List([FromQuery] TemplateQuery q, [FromQuery] PageQuery page)
    {
        var query = _db.Templates.AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(q.TemplateCode)) query = query.Where(t => t.TemplateCode.Contains(q.TemplateCode));
        if (!string.IsNullOrWhiteSpace(q.TemplateName)) query = query.Where(t => t.TemplateName.Contains(q.TemplateName));
        if (!string.IsNullOrWhiteSpace(q.Status)) query = query.Where(t => t.Status == q.Status);
        var total = await query.LongCountAsync();
        return Page(await query.OrderBy(t => t.TemplateCode).Skip(Skip(page)).Take(Take(page)).ToListAsync(), total);
    }

    /// <summary>下拉選單用：所有啟用中的範本代碼與名稱。</summary>
    [HttpGet("optionselect")]
    public async Task<IActionResult> Options()
        => Ok(AjaxResult.Success(await _db.Templates.AsNoTracking().Where(t => t.Status == "0").OrderBy(t => t.TemplateCode).Select(t => new { t.TemplateCode, t.TemplateName }).ToListAsync()));

    [RequirePermission("notify:template:query")]
    [HttpGet("{id:long}")]
    public async Task<IActionResult> Get(long id) => Ok(AjaxResult.Success(await _db.Templates.AsNoTracking().FirstOrDefaultAsync(t => t.TemplateId == id)));

    [RequirePermission("notify:template:add")]
    [Log(Title = "通知範本", BusinessType = BusinessType.Insert)]
    [HttpPost]
    public async Task<IActionResult> Add([FromBody] NotifyTemplate t)
    {
        Validate(t);
        if (await _db.Templates.AnyAsync(x => x.TemplateCode == t.TemplateCode)) throw new ServiceException($"範本代碼「{t.TemplateCode}」已存在");
        t.TemplateId = 0; t.CreateBy = MyName;
        _db.Templates.Add(t);
        await _db.SaveChangesAsync();
        return Ok(AjaxResult.Success());
    }

    [RequirePermission("notify:template:edit")]
    [Log(Title = "通知範本", BusinessType = BusinessType.Update)]
    [HttpPut]
    public async Task<IActionResult> Edit([FromBody] NotifyTemplate t)
    {
        Validate(t);
        var row = await _db.Templates.FirstOrDefaultAsync(x => x.TemplateId == t.TemplateId) ?? throw new ServiceException("範本不存在");
        if (!string.Equals(row.TemplateCode, t.TemplateCode, StringComparison.Ordinal) && await _db.Rules.AnyAsync(r => r.TemplateCode == row.TemplateCode))
            throw new ServiceException("這個範本已被通知規則使用，不能改代碼");
        if (await _db.Templates.AnyAsync(x => x.TemplateCode == t.TemplateCode && x.TemplateId != t.TemplateId)) throw new ServiceException($"範本代碼「{t.TemplateCode}」已存在");
        row.TemplateCode = t.TemplateCode; row.TemplateName = t.TemplateName; row.TitleTpl = t.TitleTpl; row.ContentTpl = t.ContentTpl; row.LinkTpl = t.LinkTpl;
        row.WeChatTemplateId = t.WeChatTemplateId; row.WeChatFieldsJson = t.WeChatFieldsJson; row.Status = t.Status; row.Remark = t.Remark; row.UpdateBy = MyName;
        await _db.SaveChangesAsync();
        return Ok(AjaxResult.Success());
    }

    [RequirePermission("notify:template:remove")]
    [Log(Title = "通知範本", BusinessType = BusinessType.Delete)]
    [HttpDelete("{ids}")]
    public async Task<IActionResult> Remove(string ids)
    {
        var list = ids.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(long.Parse).ToArray();
        var codes = await _db.Templates.Where(t => list.Contains(t.TemplateId)).Select(t => t.TemplateCode).ToListAsync();
        var used = await _db.Rules.Where(r => codes.Contains(r.TemplateCode)).Select(r => r.RuleName).Take(3).ToListAsync();
        if (used.Count > 0) throw new ServiceException($"範本正被通知規則使用（{string.Join("、", used)}），請先修改或刪除規則");
        await _db.Templates.Where(t => list.Contains(t.TemplateId)).ExecuteDeleteAsync();
        return Ok(AjaxResult.Success());
    }

    private static void Validate(NotifyTemplate t)
    {
        t.TemplateCode = (t.TemplateCode ?? "").Trim();
        if (!CodePattern().IsMatch(t.TemplateCode)) throw new ServiceException("範本代碼只能用英數字、底線、點與連字號，最長 64 字");
        if (string.IsNullOrWhiteSpace(t.TemplateName)) throw new ServiceException("範本名稱不能為空");
        if (string.IsNullOrWhiteSpace(t.ContentTpl)) throw new ServiceException("通知內容不能為空");
        if (t.Status is not ("0" or "1")) t.Status = "0";
        if (!string.IsNullOrWhiteSpace(t.WeChatFieldsJson))
        {
            try { if (JsonNode.Parse(t.WeChatFieldsJson) is not JsonObject) throw new ServiceException("微信欄位對應必須是 JSON 物件"); }
            catch (System.Text.Json.JsonException) { throw new ServiceException("微信欄位對應不是有效的 JSON"); }
        }
    }
}

// ============================================================ 通知規則與事件
[Authorize]
[ApiController]
[Route("notify/rule")]
public class NotifyRuleController : NotifyControllerBase
{
    private readonly NotifyDbContext _db;
    private readonly NotifyEventCatalog _events;
    public NotifyRuleController(NotifyDbContext db, NotifyEventCatalog events) { _db = db; _events = events; }

    public class RuleQuery { public string? RuleName { get; set; } public string? EventCode { get; set; } }

    [RequirePermission("notify:rule:list")]
    [HttpGet("list")]
    public async Task<IActionResult> List([FromQuery] RuleQuery q, [FromQuery] PageQuery page)
    {
        var query = _db.Rules.AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(q.RuleName)) query = query.Where(r => r.RuleName.Contains(q.RuleName));
        if (!string.IsNullOrWhiteSpace(q.EventCode)) query = query.Where(r => r.EventCode == q.EventCode);
        var total = await query.LongCountAsync();
        return Page(await query.OrderBy(r => r.EventCode).ThenBy(r => r.RuleId).Skip(Skip(page)).Take(Take(page)).ToListAsync(), total);
    }

    /// <summary>可選的事件（含各事件提供的參數名稱，方便撰寫範本）。</summary>
    [RequirePermission("notify:rule:list")]
    [HttpGet("events")]
    public IActionResult Events() => Ok(AjaxResult.Success(_events.All));

    [RequirePermission("notify:rule:query")]
    [HttpGet("{id:long}")]
    public async Task<IActionResult> Get(long id) => Ok(AjaxResult.Success(await _db.Rules.AsNoTracking().FirstOrDefaultAsync(r => r.RuleId == id)));

    [RequirePermission("notify:rule:add")]
    [Log(Title = "通知規則", BusinessType = BusinessType.Insert)]
    [HttpPost]
    public async Task<IActionResult> Add([FromBody] NotifyRule r)
    {
        await ValidateAsync(r);
        r.RuleId = 0; r.CreateBy = MyName;
        _db.Rules.Add(r);
        await _db.SaveChangesAsync();
        return Ok(AjaxResult.Success());
    }

    [RequirePermission("notify:rule:edit")]
    [Log(Title = "通知規則", BusinessType = BusinessType.Update)]
    [HttpPut]
    public async Task<IActionResult> Edit([FromBody] NotifyRule r)
    {
        await ValidateAsync(r);
        var row = await _db.Rules.FirstOrDefaultAsync(x => x.RuleId == r.RuleId) ?? throw new ServiceException("規則不存在");
        row.RuleName = r.RuleName; row.EventCode = r.EventCode; row.TemplateCode = r.TemplateCode; row.Channels = r.Channels;
        row.RecipientsJson = r.RecipientsJson; row.Enabled = r.Enabled; row.Remark = r.Remark; row.UpdateBy = MyName;
        await _db.SaveChangesAsync();
        return Ok(AjaxResult.Success());
    }

    [RequirePermission("notify:rule:remove")]
    [Log(Title = "通知規則", BusinessType = BusinessType.Delete)]
    [HttpDelete("{ids}")]
    public async Task<IActionResult> Remove(string ids)
    {
        var list = ids.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(long.Parse).ToArray();
        await _db.Rules.Where(x => list.Contains(x.RuleId)).ExecuteDeleteAsync();
        return Ok(AjaxResult.Success());
    }

    private async Task ValidateAsync(NotifyRule r)
    {
        if (string.IsNullOrWhiteSpace(r.RuleName)) throw new ServiceException("規則名稱不能為空");
        if (string.IsNullOrWhiteSpace(r.EventCode)) throw new ServiceException("請選擇事件");
        r.EventCode = r.EventCode.Trim();
        if (!await _db.Templates.AnyAsync(t => t.TemplateCode == r.TemplateCode)) throw new ServiceException("找不到指定的通知範本");
        var channels = (r.Channels ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct().ToList();
        if (channels.Count == 0) throw new ServiceException("請至少選一個通道");
        if (channels.Any(c => !NotifyChannels.IsValid(c))) throw new ServiceException("通道不正確");
        r.Channels = string.Join(',', channels);
        try
        {
            var arr = JsonNode.Parse(string.IsNullOrWhiteSpace(r.RecipientsJson) ? "[]" : r.RecipientsJson) as JsonArray ?? throw new ServiceException("收件對象格式不正確");
            if (arr.Count == 0) throw new ServiceException("請至少指定一個收件對象");
            foreach (var item in arr)
            {
                var type = item?["type"]?.ToString();
                if (type is not ("user" or "role" or "param" or "caller")) throw new ServiceException("收件對象類型不正確");
                if (type != "caller" && string.IsNullOrWhiteSpace(item?["value"]?.ToString())) throw new ServiceException("收件對象缺少內容");
            }
            r.RecipientsJson = arr.ToJsonString();
        }
        catch (System.Text.Json.JsonException) { throw new ServiceException("收件對象不是有效的 JSON"); }
    }
}

// ============================================================ 發送紀錄
[Authorize]
[ApiController]
[Route("notify/log")]
public class NotifyLogController : NotifyControllerBase
{
    private readonly NotifyDbContext _db;
    public NotifyLogController(NotifyDbContext db) => _db = db;

    public class LogQuery { public string? ChannelType { get; set; } public string? Status { get; set; } public string? Recipient { get; set; } public string? EventCode { get; set; } }

    [RequirePermission("notify:log:list")]
    [HttpGet("list")]
    public async Task<IActionResult> List([FromQuery] LogQuery q, [FromQuery] PageQuery page)
    {
        var query = _db.Logs.AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(q.ChannelType)) query = query.Where(l => l.ChannelType == q.ChannelType);
        if (!string.IsNullOrWhiteSpace(q.Status)) query = query.Where(l => l.Status == q.Status);
        if (!string.IsNullOrWhiteSpace(q.Recipient)) query = query.Where(l => l.Recipient.Contains(q.Recipient));
        if (!string.IsNullOrWhiteSpace(q.EventCode)) query = query.Where(l => l.EventCode == q.EventCode);
        var total = await query.LongCountAsync();
        return Page(await query.OrderByDescending(l => l.LogId).Skip(Skip(page)).Take(Take(page)).ToListAsync(), total);
    }

    [RequirePermission("notify:log:remove")]
    [Log(Title = "通知紀錄", BusinessType = BusinessType.Clean)]
    [HttpDelete("clean")]
    public async Task<IActionResult> Clean()
    {
        await _db.Logs.ExecuteDeleteAsync();
        return Ok(AjaxResult.Success());
    }
}

// ============================================================ 我的站內信與綁定（登入即可，只能看自己的）
[Authorize]
[ApiController]
[Route("notify/inbox")]
public class NotifyInboxController : NotifyControllerBase
{
    private readonly NotifyDbContext _db;
    public NotifyInboxController(NotifyDbContext db) => _db = db;

    [HttpGet("list")]
    public async Task<IActionResult> List([FromQuery] PageQuery page, [FromQuery] bool? isRead)
    {
        var uid = MyUserId;
        var query = _db.Inbox.AsNoTracking().Where(m => m.UserId == uid);
        if (isRead is not null) query = query.Where(m => m.IsRead == isRead);
        var total = await query.LongCountAsync();
        return Page(await query.OrderByDescending(m => m.MsgId).Skip(Skip(page)).Take(Take(page)).ToListAsync(), total);
    }

    [HttpGet("unreadCount")]
    public async Task<IActionResult> Unread()
    {
        var uid = MyUserId;
        return Ok(AjaxResult.Success(await _db.Inbox.CountAsync(m => m.UserId == uid && !m.IsRead)));
    }

    [HttpPut("read/{id:long}")]
    public async Task<IActionResult> Read(long id)
    {
        var uid = MyUserId;
        await _db.Inbox.Where(m => m.MsgId == id && m.UserId == uid).ExecuteUpdateAsync(s => s.SetProperty(m => m.IsRead, true));
        return Ok(AjaxResult.Success());
    }

    [HttpPut("readAll")]
    public async Task<IActionResult> ReadAll()
    {
        var uid = MyUserId;
        await _db.Inbox.Where(m => m.UserId == uid && !m.IsRead).ExecuteUpdateAsync(s => s.SetProperty(m => m.IsRead, true));
        return Ok(AjaxResult.Success());
    }

    [HttpDelete("{ids}")]
    public async Task<IActionResult> Remove(string ids)
    {
        var uid = MyUserId;
        var list = ids.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(long.Parse).ToArray();
        await _db.Inbox.Where(m => list.Contains(m.MsgId) && m.UserId == uid).ExecuteDeleteAsync();
        return Ok(AjaxResult.Success());
    }
}

[Authorize]
[ApiController]
[Route("notify/binding")]
public class NotifyBindingController : NotifyControllerBase
{
    private readonly BindingService _bindings;
    private readonly NotifyDbContext _db;
    private readonly ITenantProvider _tenants;
    public NotifyBindingController(BindingService bindings, NotifyDbContext db, ITenantProvider tenants) { _bindings = bindings; _db = db; _tenants = tenants; }

    /// <summary>我的綁定狀態，以及各通道是否已啟用（沒啟用的通道不需要綁定）。</summary>
    [HttpGet]
    public async Task<IActionResult> Mine()
    {
        var mine = await _bindings.ListAsync(MyUserId);
        var enabled = await _db.Channels.AsNoTracking().Where(c => c.Enabled).Select(c => c.ChannelType).ToListAsync();
        var data = new[] { NotifyChannels.Line, NotifyChannels.WeChat }.Select(t => new
        {
            channelType = t, name = NotifyChannels.DisplayName(t), channelEnabled = enabled.Contains(t),
            bound = mine.Any(b => b.ChannelType == t), boundAt = mine.FirstOrDefault(b => b.ChannelType == t)?.CreateTime
        });
        return Ok(AjaxResult.Success(data));
    }

    [HttpPost("code/{channel}")]
    public async Task<IActionResult> Code(string channel)
    {
        if (channel is not (NotifyChannels.Line or NotifyChannels.WeChat)) throw new ServiceException("只有 LINE 與微信需要綁定");
        if (!await _db.Channels.AnyAsync(c => c.ChannelType == channel && c.Enabled)) throw new ServiceException(NotifyChannels.DisplayName(channel) + " 通道尚未啟用，請聯絡管理員");
        var code = await _bindings.CreateCodeAsync(channel, MyUserId);
        var ajax = AjaxResult.Success();
        ajax["code2"] = code;                      // 欄位名稱避開 AjaxResult 的 code（狀態碼）
        ajax["minutes"] = 10;
        return Ok(ajax);
    }

    [HttpDelete("{channel}")]
    public async Task<IActionResult> Unbind(string channel)
    {
        await _bindings.UnbindAsync(channel, MyUserId);
        return Ok(AjaxResult.Success());
    }
}
