using System.Text.Encodings.Web;
using System.Text.Json;

namespace MarkKe.Blog;

/// <summary>附件等小型 JSON 欄位的讀寫（中文維持原文，不轉成 \uXXXX）。</summary>
public static class BlogJson
{
    private static readonly JsonSerializerOptions Options = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, PropertyNameCaseInsensitive = true };
    public static string Serialize(object value) => JsonSerializer.Serialize(value, Options);

    public sealed record AttachmentItem(string Name, string Url);

    public static List<AttachmentItem> Attachments(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return [];
        try { return JsonSerializer.Deserialize<List<AttachmentItem>>(json, Options)?.Where(a => MarkdownRenderer.IsSafe(a.Url)).ToList() ?? []; }
        catch (JsonException) { return []; }
    }
}
