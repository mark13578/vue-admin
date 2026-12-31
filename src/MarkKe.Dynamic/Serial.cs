using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using MarkKe.Common.Exceptions;

namespace MarkKe.Dynamic;

/// <summary>單號規則。<see cref="Pattern"/> 由固定文字與 <c>{…}</c> 代號組成：
/// 日期 <c>{yyyyMM}</c>、<c>{yyMMdd}</c>…；流水號 <c>{0000}</c>（幾個 0 就補幾位，只能有一個）；欄位值 <c>{field:欄位名}</c>（流水號會依這個值各自計數，例如各部門各一組）。
/// 例：<c>PO-{yyyyMM}-{0000}</c>、<c>{field:dept}-{yyMM}{000}</c>。</summary>
public sealed class SerialRule
{
    public string Pattern { get; set; } = "{yyyyMM}-{0000}";
    /// <summary>流水號歸零時機：none 不歸零、year 每年、month 每月、day 每日。</summary>
    public string Reset { get; set; } = "month";

    public static readonly string[] Resets = ["none", "year", "month", "day"];
    private static readonly Regex Token = new(@"\{([^{}]*)\}", RegexOptions.Compiled);
    private static readonly Regex SeqToken = new(@"^0+$", RegexOptions.Compiled);
    private static readonly Regex DateToken = new(@"^[yMdHms]+$", RegexOptions.Compiled);
    private static readonly Regex FieldToken = new(@"^field:([a-z][a-z0-9_]*)$", RegexOptions.Compiled);

    /// <summary>檢查規則；回傳問題清單（空 = 通過）。</summary>
    public List<string> Validate(Func<string, bool> fieldExists)
    {
        var errs = new List<string>();
        if (string.IsNullOrWhiteSpace(Pattern)) { errs.Add("單號規則不能空白"); return errs; }
        if (!Resets.Contains(Reset)) errs.Add("單號歸零時機不正確");
        var seq = 0;
        foreach (Match m in Token.Matches(Pattern))
        {
            var t = m.Groups[1].Value;
            if (SeqToken.IsMatch(t)) { seq++; if (t.Length > 12) errs.Add("流水號最多 12 位"); }
            else if (DateToken.IsMatch(t))
            {
                try { DateTime.Now.ToString(t, CultureInfo.InvariantCulture); } catch (FormatException) { errs.Add($"日期格式「{{{t}}}」不正確"); }
            }
            else if (FieldToken.Match(t) is { Success: true } fm) { if (!fieldExists(fm.Groups[1].Value)) errs.Add($"單號規則用到不存在的欄位「{fm.Groups[1].Value}」"); }
            else errs.Add($"單號規則裡有看不懂的代號「{{{t}}}」（可用日期如 {{yyyyMM}}、流水號 {{0000}}、欄位 {{field:欄位名}}）");
        }
        if (seq != 1) errs.Add("單號規則要有且只有一個流水號代號，例如 {0000}");
        var rest = Token.Replace(Pattern, "");
        if (rest.Contains('{') || rest.Contains('}')) errs.Add("單號規則的大括號沒有成對");
        if (Pattern.Length > 80) errs.Add("單號規則最長 80 字");
        return errs;
    }

    /// <summary>規則引用的欄位名。</summary>
    public IEnumerable<string> FieldRefs()
        => Token.Matches(Pattern).Select(m => FieldToken.Match(m.Groups[1].Value)).Where(x => x.Success).Select(x => x.Groups[1].Value).Distinct();

    public string PeriodKey(DateTime now) => Reset switch { "year" => now.ToString("yyyy", CultureInfo.InvariantCulture), "month" => now.ToString("yyyyMM", CultureInfo.InvariantCulture), "day" => now.ToString("yyyyMMdd", CultureInfo.InvariantCulture), _ => "" };

    /// <summary>計數器的分組鍵：歸零週期加上引用欄位的值（各值各自計數）。</summary>
    public string ScopeKey(DateTime now, Func<string, string> fieldValue)
    {
        var key = PeriodKey(now) + "|" + string.Join("|", FieldRefs().Select(fieldValue));
        return key.Length <= 190 ? key : Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)));
    }

    public string Render(DateTime now, long seq, Func<string, string> fieldValue)
        => Token.Replace(Pattern, m =>
        {
            var t = m.Groups[1].Value;
            if (SeqToken.IsMatch(t)) return seq.ToString(CultureInfo.InvariantCulture).PadLeft(t.Length, '0');
            if (FieldToken.Match(t) is { Success: true } fm) return fieldValue(fm.Groups[1].Value);
            return now.ToString(t, CultureInfo.InvariantCulture);
        });
}

/// <summary>單號計數器：每個（租戶、表單、欄位、分組鍵）一列，目前已發到哪個號。</summary>
[System.ComponentModel.DataAnnotations.Schema.Table("dyn_serial")]
public class DynSerial
{
    [System.ComponentModel.DataAnnotations.Key, System.ComponentModel.DataAnnotations.Schema.Column("serial_id")] public long SerialId { get; set; }
    [System.ComponentModel.DataAnnotations.Schema.Column("tenant_id")] public long TenantId { get; set; }
    [System.ComponentModel.DataAnnotations.Schema.Column("form_code"), System.ComponentModel.DataAnnotations.MaxLength(30)] public string FormCode { get; set; } = "";
    [System.ComponentModel.DataAnnotations.Schema.Column("field"), System.ComponentModel.DataAnnotations.MaxLength(30)] public string Field { get; set; } = "";
    [System.ComponentModel.DataAnnotations.Schema.Column("scope_key"), System.ComponentModel.DataAnnotations.MaxLength(200)] public string ScopeKey { get; set; } = "";
    [System.ComponentModel.DataAnnotations.Schema.Column("seq_no")] public long SeqNo { get; set; }
}
