using Markdig;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;

namespace MarkKe.Blog;

/// <summary>
/// Markdown 轉 HTML。文章是後台使用者寫的，仍視為不可信：原始 HTML 一律關閉（不會執行 &lt;script&gt;），
/// 連結與圖片只允許 http、https、mailto 與站內路徑，其他（例如 javascript:）換成 #。
/// </summary>
public static class MarkdownRenderer
{
    private static readonly MarkdownPipeline Pipeline = new MarkdownPipelineBuilder()
        .UseAdvancedExtensions()
        .DisableHtml()
        .Build();

    public static string ToHtml(string? markdown)
    {
        if (string.IsNullOrWhiteSpace(markdown)) return "";
        var doc = Markdown.Parse(markdown, Pipeline);
        foreach (var link in doc.Descendants<LinkInline>())
            if (link.Url is { } url && !IsSafe(url)) link.Url = "#";
        foreach (var auto in doc.Descendants<AutolinkInline>())
            if (!IsSafe(auto.Url)) auto.IsEmail = false;
        return doc.ToHtml(Pipeline);
    }

    /// <summary>純文字摘要（去掉 Markdown 標記），沒填摘要時自動取用。</summary>
    public static string ToPlainText(string? markdown, int max = 160)
    {
        if (string.IsNullOrWhiteSpace(markdown)) return "";
        var text = Markdown.ToPlainText(markdown, Pipeline).Replace('\r', ' ').Replace('\n', ' ').Trim();
        while (text.Contains("  ")) text = text.Replace("  ", " ");
        return text.Length > max ? text[..max] + "…" : text;
    }

    public static bool IsSafe(string url)
    {
        url = url.Trim();
        if (url.StartsWith('#') || url.StartsWith('/') && !url.StartsWith("//")) return true;
        return url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
            || url.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase);
    }
}
