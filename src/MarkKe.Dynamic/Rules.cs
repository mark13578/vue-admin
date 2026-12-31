using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.Extensions.DependencyInjection;
using MarkKe.Common.Exceptions;
using MarkKe.Notify;

namespace MarkKe.Dynamic;

/// <summary>設計器裡的簡單規則：條件成立時，設定欄位值、擋下儲存，或發站內信。複雜的邏輯請寫 <see cref="IDynamicHook"/>。</summary>
public static class RuleRunner
{
    public static bool Matches(IEnumerable<RuleCondition> conds, Dictionary<string, object?> row)
    {
        foreach (var c in conds)
        {
            row.TryGetValue(c.Field, out var left);
            if (!Compare(left, c.Op, c.Value)) return false;
        }
        return true;
    }

    private static bool Compare(object? left, string op, string right)
    {
        var l = left is null ? null : Convert.ToString(left, CultureInfo.InvariantCulture);
        if (op == "empty") return string.IsNullOrEmpty(l);
        if (op == "notEmpty") return !string.IsNullOrEmpty(l);
        if (l is null) return op == "ne";
        if (op == "in") return right.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Any(x => string.Equals(x, l, StringComparison.OrdinalIgnoreCase));
        if (op == "contains") return l.Contains(right, StringComparison.OrdinalIgnoreCase);
        var numeric = decimal.TryParse(l, NumberStyles.Number | NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var a) & decimal.TryParse(right, NumberStyles.Number | NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var b);
        int cmp = numeric ? a.CompareTo(b) : string.Compare(l, right, StringComparison.OrdinalIgnoreCase);
        return op switch { "eq" => cmp == 0, "ne" => cmp != 0, "gt" => cmp > 0, "ge" => cmp >= 0, "lt" => cmp < 0, "le" => cmp <= 0, _ => false };
    }

    private static readonly Regex Tpl = new(@"\{\{\s*(\w+)\s*\}\}", RegexOptions.Compiled);
    public static string Render(string? template, Dictionary<string, object?> row)
        => Tpl.Replace(template ?? "", m => row.TryGetValue(m.Groups[1].Value, out var v) ? Text(v) : "");

    /// <summary>MySQL 的 DECIMAL 讀回來帶固定小數位（20000.00），SQLite 不會；統一去掉多餘的 0，訊息才一致。</summary>
    private static string Text(object? v) => v switch { null => "", decimal d => (d / 1.0000000000000000000000000000m).ToString(CultureInfo.InvariantCulture), _ => Convert.ToString(v, CultureInfo.InvariantCulture) ?? "" };

    /// <summary>執行某時機的規則。<paramref name="row"/> 會被 setField 直接改動；回傳要額外寫回資料庫的欄位（afterSave／afterApproved 等儲存後時機用）。</summary>
    public static async Task<Dictionary<string, object?>> RunAsync(FormDef def, string on, Dictionary<string, object?> row, IServiceProvider sp, string? link, CancellationToken ct)
    {
        var changed = new Dictionary<string, object?>();
        foreach (var r in def.Rules.Where(r => r.On == on))
        {
            if (!Matches(r.Conditions, row)) continue;
            switch (r.Action)
            {
                case "setField":
                {
                    var f = def.Field(r.Field!)!;
                    var v = Values.Coerce(new FieldDef { Label = f.Label, Type = f.Type, Length = f.Length, Scale = f.Scale, Options = f.Options, Required = false }, Render(r.Value, row));
                    row[f.Name] = v; changed[f.Name] = v;
                    break;
                }
                case "reject":
                    throw new ServiceException(Render(r.Message, row));
                case "notify":
                {
                    var notifier = sp.GetService<INotifier>();
                    if (notifier is null) break;
                    long? uid = r.UserId;
                    if (!string.IsNullOrWhiteSpace(r.UserField) && row.TryGetValue(r.UserField!, out var uv) && uv is not null && long.TryParse(Convert.ToString(uv, CultureInfo.InvariantCulture), out var parsed)) uid = parsed;
                    if (uid is null) break;
                    await notifier.SendAsync(new NotifyRequest
                    {
                        Recipients = [NotifyRecipient.User(uid.Value)], Channels = [NotifyChannels.InApp],
                        Title = Render(r.Title, row), Content = Render(r.Content, row), Link = link
                    }, ct);
                    break;
                }
            }
        }
        return changed;
    }
}
