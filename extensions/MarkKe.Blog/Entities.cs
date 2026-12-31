using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace MarkKe.Blog;

public abstract class BlogEntity
{
    [Column("tenant_id")] public long TenantId { get; set; }
    [Column("create_by"), MaxLength(64)] public string? CreateBy { get; set; }
    [Column("create_time")] public DateTime? CreateTime { get; set; }
    [Column("update_by"), MaxLength(64)] public string? UpdateBy { get; set; }
    [Column("update_time")] public DateTime? UpdateTime { get; set; }
}

[Table("blog_category")]
public class BlogCategory : BlogEntity
{
    [Key, Column("category_id")] public long CategoryId { get; set; }
    [Column("category_name"), MaxLength(50)] public string CategoryName { get; set; } = "";
    /// <summary>分類圖片網址（選填）。</summary>
    [Column("cover"), MaxLength(500)] public string? Cover { get; set; }
    [Column("order_num")] public int OrderNum { get; set; }
}

[Table("blog_tag")]
public class BlogTag : BlogEntity
{
    [Key, Column("tag_id")] public long TagId { get; set; }
    [Column("tag_name"), MaxLength(50)] public string TagName { get; set; } = "";
}

[Table("blog_article")]
public class BlogArticle : BlogEntity
{
    [Key, Column("article_id")] public long ArticleId { get; set; }
    [Column("title"), MaxLength(200)] public string Title { get; set; } = "";
    [Column("summary"), MaxLength(500)] public string? Summary { get; set; }
    /// <summary>內容：<see cref="ContentType"/> 為 md 時是 Markdown 原文，html 時是富文本編輯器產生的 HTML（輸出時一律過濾）。</summary>
    [Column("content")] public string Content { get; set; } = "";
    /// <summary>md 或 html。</summary>
    [Column("content_type"), MaxLength(8)] public string ContentType { get; set; } = "md";
    /// <summary>附件，JSON 陣列：[{"name":"…","url":"…"}]。</summary>
    [Column("attachments"), MaxLength(2000)] public string? Attachments { get; set; }
    [Column("cover"), MaxLength(500)] public string? Cover { get; set; }
    [Column("category_id")] public long? CategoryId { get; set; }
    /// <summary>0 草稿、1 已發布。</summary>
    [Column("status"), MaxLength(1)] public string Status { get; set; } = "0";
    [Column("pinned")] public bool Pinned { get; set; }
    [Column("allow_comment")] public bool AllowComment { get; set; } = true;
    [Column("views")] public int Views { get; set; }
    [Column("publish_time")] public DateTime? PublishTime { get; set; }
}

[Table("blog_article_tag")]
public class BlogArticleTag
{
    [Column("tenant_id")] public long TenantId { get; set; }
    [Column("article_id")] public long ArticleId { get; set; }
    [Column("tag_id")] public long TagId { get; set; }
}

[Table("blog_comment")]
public class BlogComment
{
    [Key, Column("comment_id")] public long CommentId { get; set; }
    [Column("tenant_id")] public long TenantId { get; set; }
    [Column("article_id")] public long ArticleId { get; set; }
    [Column("nickname"), MaxLength(50)] public string Nickname { get; set; } = "";
    [Column("email"), MaxLength(100)] public string? Email { get; set; }
    [Column("content"), MaxLength(1000)] public string Content { get; set; } = "";
    [Column("ip"), MaxLength(64)] public string? Ip { get; set; }
    /// <summary>瀏覽器資訊（追查用）。</summary>
    [Column("user_agent"), MaxLength(300)] public string? UserAgent { get; set; }
    /// <summary>0 待審核、1 已顯示。</summary>
    [Column("status"), MaxLength(1)] public string Status { get; set; } = "0";
    /// <summary>回覆哪一則（空值 = 頂層）。</summary>
    [Column("parent_id")] public long? ParentId { get; set; }
    /// <summary>所屬的頂層留言（回覆的回覆都歸到同一則底下）。</summary>
    [Column("main_id")] public long? MainId { get; set; }
    [Column("like_num")] public int LikeNum { get; set; }
    /// <summary>站長回覆。</summary>
    [Column("is_author")] public bool IsAuthor { get; set; }
    [Column("create_time")] public DateTime? CreateTime { get; set; }
}

/// <summary>隨筆：短篇的日常記錄，用 Markdown 撰寫，前台以時間軸顯示。</summary>
[Table("blog_essay")]
public class BlogEssay : BlogEntity
{
    [Key, Column("essay_id")] public long EssayId { get; set; }
    [Column("content"), MaxLength(4000)] public string Content { get; set; } = "";
    [Column("status"), MaxLength(1)] public string Status { get; set; } = "1";
    [Column("pinned")] public bool Pinned { get; set; }
    [Column("publish_time")] public DateTime? PublishTime { get; set; }
}

/// <summary>友情連結。</summary>
[Table("blog_link")]
public class BlogLink : BlogEntity
{
    [Key, Column("link_id")] public long LinkId { get; set; }
    [Column("link_name"), MaxLength(50)] public string LinkName { get; set; } = "";
    [Column("url"), MaxLength(500)] public string Url { get; set; } = "";
    [Column("logo"), MaxLength(500)] public string? Logo { get; set; }
    [Column("description"), MaxLength(200)] public string? Description { get; set; }
    [Column("order_num")] public int OrderNum { get; set; }
    [Column("status"), MaxLength(1)] public string Status { get; set; } = "0";
}

/// <summary>上傳的檔案（圖片、附件）。</summary>
[Table("blog_file")]
public class BlogFile : BlogEntity
{
    [Key, Column("file_id")] public long FileId { get; set; }
    [Column("file_name"), MaxLength(200)] public string FileName { get; set; } = "";
    [Column("ext"), MaxLength(16)] public string Ext { get; set; } = "";
    [Column("size")] public long Size { get; set; }
    [Column("url"), MaxLength(500)] public string Url { get; set; } = "";
    /// <summary>存放位置：local、ftp、r2（刪除時要知道去哪裡刪）。</summary>
    [Column("storage"), MaxLength(10)] public string Storage { get; set; } = "local";
    /// <summary>在該儲存空間內的相對路徑。</summary>
    [Column("object_key"), MaxLength(300)] public string? ObjectKey { get; set; }
}

/// <summary>留言黑名單：依 IP 或暱稱擋下留言。</summary>
[Table("blog_block")]
public class BlogBlock : BlogEntity
{
    [Key, Column("block_id")] public long BlockId { get; set; }
    /// <summary>ip 或 nickname。</summary>
    [Column("kind"), MaxLength(10)] public string Kind { get; set; } = "ip";
    [Column("value"), MaxLength(100)] public string Value { get; set; } = "";
    [Column("reason"), MaxLength(200)] public string? Reason { get; set; }
}

/// <summary>部落格的租戶設定（鍵值）。目前只有 storage：檔案存放位置。</summary>
[Table("blog_setting")]
public class BlogSetting : BlogEntity
{
    [Key, Column("setting_id")] public long SettingId { get; set; }
    [Column("setting_key"), MaxLength(50)] public string Key { get; set; } = "";
    [Column("setting_value"), MaxLength(4000)] public string Value { get; set; } = "{}";
}
