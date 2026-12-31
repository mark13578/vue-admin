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
    /// <summary>Markdown 原文。</summary>
    [Column("content")] public string Content { get; set; } = "";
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
    /// <summary>0 待審核、1 已顯示。</summary>
    [Column("status"), MaxLength(1)] public string Status { get; set; } = "0";
    [Column("create_time")] public DateTime? CreateTime { get; set; }
}
