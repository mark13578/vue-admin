using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using MarkKe.Data;

namespace MarkKe.Tests;

/// <summary>
/// 測試用資料庫。預設是每次一個暫存 SQLite 檔；設定環境變數即可改用真實的資料庫伺服器，同一套測試照跑：
/// <code>
/// MARKKE_TEST_PROVIDER    sqlite（預設）| mysql | sqlserver | postgresql
/// MARKKE_TEST_CONNECTION  連線字串範本，資料庫名稱的位置寫 {db}，例如
///   mysql       Server=localhost;Port=3306;User=root;Password=xxx;Database={db}
///   sqlserver   Server=localhost,1433;User Id=sa;Password=xxx;TrustServerCertificate=True;Database={db}
///   postgresql  Host=localhost;Port=5432;Username=postgres;Password=xxx;Database={db}
/// </code>
/// 每個測試類別會建立一個名為 markke_t_xxxxxxxx 的資料庫，測完自動刪除，所以帳號需要「建立／刪除資料庫」的權限。
/// 請不要指向正式或有資料的伺服器。
/// </summary>
public sealed class TestDatabase : IDisposable
{
    public static string Provider => (Environment.GetEnvironmentVariable("MARKKE_TEST_PROVIDER") ?? "sqlite").Trim().ToLowerInvariant() switch
    {
        "mariadb" => "mysql",
        "mssql" => "sqlserver",
        "postgres" or "npgsql" => "postgresql",
        var p => p
    };

    public static bool IsSqlite => Provider == "sqlite";

    private readonly string? _file;
    private readonly string? _dbName;

    /// <summary>給應用程式的 Database:Provider 設定值。</summary>
    public string ProviderName => Provider;
    public string ConnectionString { get; }

    private TestDatabase()
    {
        if (IsSqlite)
        {
            _file = Path.Combine(Path.GetTempPath(), $"markke-test-{Guid.NewGuid():N}.db");
            ConnectionString = $"Data Source={_file}";
            return;
        }

        var template = Environment.GetEnvironmentVariable("MARKKE_TEST_CONNECTION");
        if (string.IsNullOrWhiteSpace(template) || !template.Contains("{db}"))
            throw new InvalidOperationException("使用 " + Provider + " 需要設定環境變數 MARKKE_TEST_CONNECTION，並在資料庫名稱的位置寫 {db}（見 TestDatabase.cs 說明）");
        _dbName = "markke_t_" + Guid.NewGuid().ToString("N")[..8];
        ConnectionString = template.Replace("{db}", _dbName);
    }

    public static TestDatabase Create() => new();

    public DbContextOptions<MarkKeDbContext> Options()
    {
        var b = new DbContextOptionsBuilder<MarkKeDbContext>();
        switch (Provider)
        {
            case "sqlite": b.UseSqlite(ConnectionString); break;
            case "mysql": b.UseMySQL(ConnectionString); break;
            case "sqlserver": b.UseSqlServer(ConnectionString); break;
            case "postgresql": b.UseNpgsql(ConnectionString); break;
            default: throw new InvalidOperationException("不支援的資料庫提供者：" + Provider);
        }
        return b.Options;
    }

    /// <summary>建立資料庫並完成種子資料（與應用程式啟動時相同）。</summary>
    public async Task<MarkKeDbContext> OpenSeededAsync()
    {
        var db = new MarkKeDbContext(Options());
        await DatabaseSeeder.InitializeAsync(db);
        return db;
    }

    // ---- 讓「舊資料庫升級」類測試能用各資料庫的語法模擬舊結構 ----
    public static string Q(string name) => Provider switch
    {
        "sqlserver" => "[" + name + "]",
        "mysql" => "`" + name + "`",
        _ => "\"" + name + "\""
    };

    public static string DropIndexSql(string index, string table) => Provider switch
    {
        "sqlserver" or "mysql" => $"DROP INDEX {Q(index)} ON {Q(table)}",
        _ => $"DROP INDEX {Q(index)}"
    };

    public void Dispose()
    {
        if (IsSqlite)
        {
            SqliteConnection.ClearAllPools();
            foreach (var f in new[] { _file!, _file + "-wal", _file + "-shm" })
                try { File.Delete(f); } catch { /* 忽略暫存檔清理失敗 */ }
            return;
        }

        try
        {
            using var db = new MarkKeDbContext(Options());
            db.Database.EnsureDeleted();
        }
        catch (Exception ex)
        {
            // 清不掉就留下來，讓使用者知道要手動刪（資料庫名稱帶有 markke_t_ 前綴）
            Console.Error.WriteLine($"[TestDatabase] 無法刪除測試資料庫 {_dbName}：{ex.Message}");
        }
    }
}

/// <summary>只在 SQLite 上執行：程式碼產生器目前只有 SQLite 能用 SQL 建表、讀取實際結構；其他資料庫會顯示為「略過」。</summary>
public sealed class SqliteOnlyFactAttribute : FactAttribute
{
    public SqliteOnlyFactAttribute() { if (!TestDatabase.IsSqlite) Skip = "程式碼產生器目前只支援 SQLite 的實際資料表（見 docs/verify-databases.md）"; }
}

public sealed class SqliteOnlyTheoryAttribute : TheoryAttribute
{
    public SqliteOnlyTheoryAttribute() { if (!TestDatabase.IsSqlite) Skip = "程式碼產生器目前只支援 SQLite 的實際資料表（見 docs/verify-databases.md）"; }
}
