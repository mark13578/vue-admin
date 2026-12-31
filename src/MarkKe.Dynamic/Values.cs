using System.Globalization;
using System.Text.Json;
using MarkKe.Common.Exceptions;

namespace MarkKe.Dynamic;

/// <summary>把前端送來的值依欄位型別轉成資料庫要的型別，不合就用中文訊息擋下。</summary>
public static class Values
{
    public static object? Plain(object? v)
    {
        if (v is JsonElement e)
            return e.ValueKind switch
            {
                JsonValueKind.Null or JsonValueKind.Undefined => null,
                JsonValueKind.String => e.GetString(),
                JsonValueKind.Number => e.TryGetInt64(out var l) ? l : e.GetDecimal(),
                JsonValueKind.True => true,
                JsonValueKind.False => false,
                _ => e.GetRawText()
            };
        return v;
    }

    public static object? Coerce(FieldDef f, object? raw)
    {
        var v = Plain(raw);
        if (v is string s0) { v = s0.Trim(); if ((string)v == "") v = null; }
        if (v is null)
        {
            if (f.Required) throw new ServiceException($"「{f.Label}」必填");
            return null;
        }
        switch (f.Type)
        {
            case FieldTypes.String:
            case FieldTypes.Text:
            {
                var s = Convert.ToString(v, CultureInfo.InvariantCulture)!;
                if (f.Type == FieldTypes.String && s.Length > f.Length) throw new ServiceException($"「{f.Label}」最長 {f.Length} 字");
                return s;
            }
            case FieldTypes.Select:
            {
                var s = Convert.ToString(v, CultureInfo.InvariantCulture)!;
                if (!f.Options.Any(o => o.Value == s)) throw new ServiceException($"「{f.Label}」不是有效的選項");
                return s;
            }
            case FieldTypes.File:
            {
                var rawIds = Convert.ToString(v, CultureInfo.InvariantCulture)!.Trim().Trim((char)91, (char)93);
                var ids = rawIds.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(x => long.TryParse(x.Trim('"'), out var n) ? n : throw new ServiceException($"「{f.Label}」附件資料不正確")).Distinct().ToList();
                if (ids.Count == 0) { if (f.Required) throw new ServiceException($"「{f.Label}」必填"); return null; }
                if (ids.Count > Math.Max(f.MaxFiles, 1)) throw new ServiceException($"「{f.Label}」最多 {Math.Max(f.MaxFiles, 1)} 個檔案");
                return string.Join(',', ids);
            }
            case FieldTypes.Dict:
            {
                var s = Convert.ToString(v, CultureInfo.InvariantCulture)!;
                if (s.Length > 100) throw new ServiceException($"「{f.Label}」值太長");
                return s;
            }
            case FieldTypes.Int:
            case FieldTypes.User:
            case FieldTypes.Dept:
                if (v is long l) return l;
                if (v is decimal dm && dm == decimal.Truncate(dm)) return (long)dm;
                if (v is string si && long.TryParse(si, NumberStyles.Integer, CultureInfo.InvariantCulture, out var pl)) return pl;
                throw new ServiceException($"「{f.Label}」要是整數");
            case FieldTypes.Decimal:
            {
                decimal d;
                if (v is long l2) d = l2;
                else if (v is decimal d2) d = d2;
                else if (v is string sd && decimal.TryParse(sd, NumberStyles.Number | NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var pd)) d = pd;
                else throw new ServiceException($"「{f.Label}」要是數字");
                return decimal.Round(d, f.Scale);
            }
            case FieldTypes.Bool:
                if (v is bool b) return b;
                if (v is long lb) return lb != 0;
                if (v is string sb) { var t = sb.ToLowerInvariant(); if (t is "true" or "1" or "y" or "yes") return true; if (t is "false" or "0" or "n" or "no") return false; }
                throw new ServiceException($"「{f.Label}」要是是／否");
            case FieldTypes.Date:
            {
                var s = Convert.ToString(v, CultureInfo.InvariantCulture)!;
                if (s.Length >= 10 && DateTime.TryParseExact(s[..10], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var dt)) return dt.Date;
                throw new ServiceException($"「{f.Label}」日期格式要是 yyyy-MM-dd");
            }
            case FieldTypes.DateTime:
            {
                var s = Convert.ToString(v, CultureInfo.InvariantCulture)!;
                if (DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.None, out var dt)) return DateTime.SpecifyKind(dt, DateTimeKind.Unspecified);
                throw new ServiceException($"「{f.Label}」時間格式要是 yyyy-MM-dd HH:mm:ss");
            }
        }
        return v;
    }

    /// <summary>資料庫讀出的值轉成好序列化、各資料庫一致的樣子。</summary>
    public static object? FromDb(FieldDef? f, string column, object? v)
    {
        if (v is null or DBNull) return null;
        if (column is SystemColumns.CreateTime or SystemColumns.UpdateTime) return AsIso(v);
        if (f is null) return v is byte or short or int ? Convert.ToInt64(v) : v;
        switch (f.Type)
        {
            case FieldTypes.Bool: return v is bool b ? b : Convert.ToInt64(v, CultureInfo.InvariantCulture) != 0;
            case FieldTypes.Int or FieldTypes.User or FieldTypes.Dept: return Convert.ToInt64(v, CultureInfo.InvariantCulture);
            case FieldTypes.Decimal: return Convert.ToDecimal(v, CultureInfo.InvariantCulture);
            case FieldTypes.Date: return v is DateTime d ? d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : Convert.ToString(v, CultureInfo.InvariantCulture)![..Math.Min(10, Convert.ToString(v, CultureInfo.InvariantCulture)!.Length)];
            case FieldTypes.DateTime: return v is DateTime dt ? dt.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) : Convert.ToString(v, CultureInfo.InvariantCulture)!.Replace('T', ' ').Split('.')[0];
            default: return Convert.ToString(v, CultureInfo.InvariantCulture);
        }
    }

    private static string AsIso(object v) => v is DateTime d ? DateTime.SpecifyKind(d, DateTimeKind.Utc).ToString("yyyy-MM-ddTHH:mm:ss'Z'", CultureInfo.InvariantCulture)
        : DateTime.TryParse(Convert.ToString(v, CultureInfo.InvariantCulture), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var p) ? p.ToString("yyyy-MM-ddTHH:mm:ss'Z'", CultureInfo.InvariantCulture) : Convert.ToString(v, CultureInfo.InvariantCulture)!;
}
