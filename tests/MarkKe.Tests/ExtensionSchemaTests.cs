using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using MarkKe.Data;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace MarkKe.Tests;

/// <summary>擴充模組資料表的自動補齊：模擬「舊版已安裝、新版多了欄位與資料表」。</summary>
public class ExtensionSchemaTests : IDisposable
{
    private readonly string _file = Path.Combine(Path.GetTempPath(), $"markke-schema-{Guid.NewGuid():N}.db");
    private DbContextOptions<T> Options<T>() where T : DbContext => new DbContextOptionsBuilder<T>().UseSqlite($"Data Source={_file}").Options;

    public void Dispose() { SqliteConnection.ClearAllPools(); try { File.Delete(_file); } catch (IOException) { } }

    // 第 1 版
    [Table("demo_item")] public class ItemV1 { [Key] public long Id { get; set; } [MaxLength(50)] public string Name { get; set; } = ""; }
    public class V1 : DbContext { public V1(DbContextOptions<V1> o) : base(o) { } public DbSet<ItemV1> Items => Set<ItemV1>(); }

    // 第 2 版：同一張表多了欄位（必填字串、必填數字、可為空），另外多了一張表（含索引）
    [Table("demo_item")] public class ItemV2
    {
        [Key] public long Id { get; set; }
        [MaxLength(50)] public string Name { get; set; } = "";
        [MaxLength(20)] public string Kind { get; set; } = "";
        public int Score { get; set; }
        public bool Active { get; set; }
        public DateTime? DueTime { get; set; }
    }
    [Table("demo_tag")] public class TagV2 { [Key] public long TagId { get; set; } [MaxLength(30)] public string TagName { get; set; } = ""; }
    public class V2 : DbContext
    {
        public V2(DbContextOptions<V2> o) : base(o) { }
        public DbSet<ItemV2> Items => Set<ItemV2>();
        public DbSet<TagV2> Tags => Set<TagV2>();
        protected override void OnModelCreating(ModelBuilder b) => b.Entity<TagV2>().HasIndex(t => t.TagName).IsUnique();
    }

    [Fact]
    public async Task Fresh_database_gets_all_tables_and_second_call_changes_nothing()
    {
        await using var db = new V2(Options<V2>());
        Assert.True(await ExtensionTables.EnsureCreatedAsync(db));
        Assert.False(await ExtensionTables.EnsureCreatedAsync(db));
        db.Items.Add(new ItemV2 { Name = "a", Kind = "k", Score = 3 });
        db.Tags.Add(new TagV2 { TagName = "t" });
        await db.SaveChangesAsync();
        Assert.Equal(1, await db.Tags.CountAsync());
    }

    [Fact]
    public async Task Upgrading_adds_missing_columns_and_tables_and_keeps_existing_rows()
    {
        await using (var v1 = new V1(Options<V1>()))
        {
            Assert.True(await ExtensionTables.EnsureCreatedAsync(v1));
            v1.Items.Add(new ItemV1 { Name = "舊資料" });
            await v1.SaveChangesAsync();
        }

        await using var v2 = new V2(Options<V2>());
        var statements = await ExtensionTables.SyncSchemaAsync(v2);
        Assert.Contains(statements, s => s.Contains("demo_tag") && s.Contains("CREATE TABLE"));
        Assert.Contains(statements, s => s.Contains("demo_tag") && s.Contains("CREATE UNIQUE INDEX"));
        Assert.Equal(4, statements.Count(s => s.Contains("ALTER TABLE") && s.Contains("demo_item")));      // Kind、Score、Active、DueTime

        var old = await v2.Items.SingleAsync();                    // 舊資料還在，新增的必填欄位是型別預設值
        Assert.Equal("舊資料", old.Name);
        Assert.Equal("", old.Kind); Assert.Equal(0, old.Score); Assert.False(old.Active); Assert.Null(old.DueTime);

        v2.Items.Add(new ItemV2 { Name = "新", Kind = "x", Score = 9, Active = true, DueTime = DateTime.UtcNow });
        v2.Tags.Add(new TagV2 { TagName = "x" });
        await v2.SaveChangesAsync();
        Assert.Equal(2, await v2.Items.CountAsync());

        Assert.Empty(await ExtensionTables.SyncSchemaAsync(v2));   // 再跑一次沒有差異
    }

    [Fact]
    public async Task Partially_present_tables_no_longer_throw_and_only_the_missing_table_is_created()
    {
        await using (var v1 = new V1(Options<V1>())) await ExtensionTables.EnsureCreatedAsync(v1);   // 只有 demo_item（舊欄位）
        await using var v2 = new V2(Options<V2>());
        Assert.True(await ExtensionTables.EnsureCreatedAsync(v2));
        Assert.Equal(0, await v2.Tags.CountAsync());
    }
}
