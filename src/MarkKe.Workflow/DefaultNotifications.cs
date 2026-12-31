using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using MarkKe.Notify;

namespace MarkKe.Workflow;

/// <summary>簽核的預設通知範本與規則（站內信）。使用者可一鍵建立，之後在通知中心自行調整通道與對象。</summary>
public static class DefaultNotifications
{
    private record Def(string Event, string Code, string Name, string Title, string Content, string[] Recipients, bool Enabled, string Remark);

    private static readonly Def[] Defs =
    [
        new("wf.task", "wf_task", "簽核：新的待辦", "待辦：{{title}}", "「{{title}}」（{{definition}}，起單人 {{initiator}}）輪到你處理：{{node}}。", ["assigneeId"], true, "通知簽核人有新待辦（含加簽完成後恢復）"),
        new("wf.returned", "wf_returned", "簽核：被退回", "被退回：{{title}}", "「{{title}}」在「{{node}}」被退回。意見：{{comment}}", ["initiatorId"], true, "通知起單人（退回起單人時需要重新送出）"),
        new("wf.transferred", "wf_transferred", "簽核：轉交給你", "轉交給你：{{title}}", "{{fromUser}} 把「{{title}}」的「{{node}}」轉交給你處理。意見：{{comment}}", ["assigneeId"], true, "通知被轉交的人"),
        new("wf.addsign", "wf_addsign", "簽核：請你加簽", "請你加簽：{{title}}", "「{{title}}」的「{{node}}」請你先表示意見。意見：{{comment}}", ["assigneeId"], true, "通知被加簽的人"),
        new("wf.overdue", "wf_overdue", "簽核：待辦逾時", "逾時未處理：{{title}}", "「{{title}}」的「{{node}}」已超過期限，簽核人 {{assignee}} 尚未處理。", ["assigneeId", "initiatorId"], true, "同時通知簽核人與起單人"),
        new("wf.finished", "wf_finished", "簽核：結案", "結案：{{title}}（{{resultText}}）", "你發起的「{{title}}」已結案：{{resultText}}。", ["initiatorId"], true, "通知起單人結果"),
        new("wf.started", "wf_started", "簽核：起單通知", "已送出：{{title}}", "你發起的「{{title}}」（{{definition}}）已送出。", ["initiatorId"], false, "預設停用（起單人自己知道）；需要時再啟用"),
        new("wf.vote", "wf_vote", "簽核：會簽表態", "會簽進度：{{title}}", "「{{title}}」的「{{node}}」{{voter}} 表態：{{action}}。", ["initiatorId"], false, "預設停用（會簽人數多時通知較多）；需要時再啟用"),
    ];

    public record Result(int TemplatesAdded, int RulesAdded, int Skipped, bool InAppEnabled);

    /// <summary>建立缺少的範本與規則；已有的不動，某個事件已有使用者自己的規則時也略過，不會重複通知。可重複執行。</summary>
    public static async Task<Result> EnsureAsync(NotifyDbContext db, CancellationToken ct = default)
    {
        int tpl = 0, rules = 0, skipped = 0;
        // 站內信通道要啟用才會送出；沒有設定或停用時一併啟用（只影響站內信，其他通道不動）
        var inApp = await db.Channels.FirstOrDefaultAsync(c => c.ChannelType == NotifyChannels.InApp, ct);
        var enabledNow = false;
        if (inApp is null) { db.Channels.Add(new NotifyChannel { ChannelType = NotifyChannels.InApp, Enabled = true, ConfigJson = "{}" }); enabledNow = true; }
        else if (!inApp.Enabled) { inApp.Enabled = true; enabledNow = true; }
        var haveTemplates = await db.Templates.Select(t => t.TemplateCode).ToListAsync(ct);
        var ruleEvents = await db.Rules.Select(r => r.EventCode).ToListAsync(ct);
        foreach (var d in Defs)
        {
            if (!haveTemplates.Contains(d.Code))
            {
                db.Templates.Add(new NotifyTemplate { TemplateCode = d.Code, TemplateName = d.Name, TitleTpl = d.Title, ContentTpl = d.Content, LinkTpl = "{{link}}", Status = "0", Remark = d.Remark });
                tpl++;
            }
            if (ruleEvents.Contains(d.Event)) { skipped++; continue; }
            db.Rules.Add(new NotifyRule
            {
                RuleName = d.Name, EventCode = d.Event, TemplateCode = d.Code, Channels = NotifyChannels.InApp, Enabled = d.Enabled, Remark = d.Remark,
                RecipientsJson = JsonSerializer.Serialize(d.Recipients.Select(p => new { type = "param", value = p }))
            });
            rules++;
        }
        await db.SaveChangesAsync(ct);
        return new(tpl, rules, skipped, enabledNow);
    }
}
