using System.Net;
using System.Text.RegularExpressions;
using Ganss.Xss;
using Markdig;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;

namespace MarkKe.Blog;

/// <summary>
/// 文章內容轉 HTML。內容是後台使用者寫的，仍視為不可信：
/// Markdown 的原始 HTML 一律關閉、連結與圖片只允許 http、https、mailto 與站內路徑；
/// 富文本（HTML）用白名單過濾，移除 script、iframe、事件屬性、行內樣式與 javascript: 網址。
/// </summary>
public static partial class MarkdownRenderer
{
    private static readonly MarkdownPipeline Pipeline = new MarkdownPipelineBuilder()
        .UseAdvancedExtensions()
        .DisableHtml()
        .Build();

    private static readonly HtmlSanitizer Sanitizer = CreateSanitizer();

    private static HtmlSanitizer CreateSanitizer()
    {
        var s = new HtmlSanitizer();
        s.AllowedAttributes.Add("class");                      // 富文本編輯器用 class 表示對齊與縮排（ql-align-center…）
        s.AllowedAttributes.Add("target");
        s.AllowedSchemes.Clear();                              // 只允許這幾種網址
        foreach (var scheme in new[] { "http", "https", "mailto" }) s.AllowedSchemes.Add(scheme);
        s.PostProcessNode += (_, e) =>
        {
            // 對外連結一律加 rel，避免新分頁反向控制原頁面
            if (e.Node is AngleSharp.Dom.IElement { LocalName: "a" } a && a.HasAttribute("target")) a.SetAttribute("rel", "noopener noreferrer nofollow");
        };
        return s;
    }

    public static string ToHtml(string? content, string contentType = "md")
    {
        if (string.IsNullOrWhiteSpace(content)) return "";
        if (contentType == "html") return Sanitizer.Sanitize(content);
        var doc = Markdown.Parse(content, Pipeline);
        foreach (var link in doc.Descendants<LinkInline>())
            if (link.Url is { } url && !IsSafe(url)) link.Url = "#";
        foreach (var auto in doc.Descendants<AutolinkInline>())
            if (!IsSafe(auto.Url)) auto.IsEmail = false;
        return doc.ToHtml(Pipeline);
    }

    /// <summary>純文字摘要（去掉標記），沒填摘要時自動取用。</summary>
    public static string ToPlainText(string? content, int max = 160, string contentType = "md")
    {
        if (string.IsNullOrWhiteSpace(content)) return "";
        string text;
        if (contentType == "html") text = WebUtility.HtmlDecode(Tags().Replace(Sanitizer.Sanitize(content), " "));
        else text = Markdown.ToPlainText(content, Pipeline);
        text = Spaces().Replace(text.Replace('\r', ' ').Replace('\n', ' '), " ").Trim();
        return text.Length > max ? text[..max] + "…" : text;
    }

    [GeneratedRegex("<[^>]+>")] private static partial Regex Tags();
    [GeneratedRegex(@"\s{2,}")] private static partial Regex Spaces();

    public static bool IsSafe(string url)
    {
        url = url.Trim();
        if (url.StartsWith('#') || url.StartsWith('/') && !url.StartsWith("//")) return true;
        return url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
            || url.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase);
    }
}
