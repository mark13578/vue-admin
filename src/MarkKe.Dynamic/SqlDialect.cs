namespace MarkKe.Dynamic;

/// <summary>四種資料庫（SQLite、MySQL、SQL Server、PostgreSQL）的 SQL 差異。只有這裡知道方言，其餘程式碼一律走這層。</summary>
public sealed class SqlDialect
{
    public enum Kind { Sqlite, MySql, SqlServer, Postgres }
    public Kind Provider { get; }
    private SqlDialect(Kind k) => Provider = k;

    public static SqlDialect FromProviderName(string? name)
    {
        var n = (name ?? "").ToLowerInvariant();
        if (n.Contains("sqlserver")) return new(Kind.SqlServer);
        if (n.Contains("npgsql") || n.Contains("postgre")) return new(Kind.Postgres);
        if (n.Contains("mysql")) return new(Kind.MySql);
        return new(Kind.Sqlite);
    }

    public string Q(string identifier) => Provider switch
    {
        Kind.MySql => $"`{identifier}`",
        Kind.SqlServer => $"[{identifier}]",
        _ => $"\"{identifier}\""
    };

    public string PrimaryKey => Provider switch
    {
        Kind.Sqlite => "INTEGER PRIMARY KEY AUTOINCREMENT",
        Kind.MySql => "BIGINT AUTO_INCREMENT PRIMARY KEY",
        Kind.SqlServer => "BIGINT IDENTITY(1,1) PRIMARY KEY",
        _ => "BIGSERIAL PRIMARY KEY"
    };

    public string ColumnType(FieldDef f) => f.Type switch
    {
        FieldTypes.String or FieldTypes.Select or FieldTypes.Dict or FieldTypes.Serial => Provider switch { Kind.Sqlite => "TEXT", Kind.SqlServer => $"NVARCHAR({Math.Max(f.Length, f.Type != FieldTypes.String ? 100 : 1)})", _ => $"VARCHAR({Math.Max(f.Length, f.Type != FieldTypes.String ? 100 : 1)})" },
        FieldTypes.Text or FieldTypes.File => Provider switch { Kind.MySql => "LONGTEXT", Kind.SqlServer => "NVARCHAR(MAX)", _ => "TEXT" },
        FieldTypes.Int or FieldTypes.User or FieldTypes.Dept => Provider switch { Kind.Sqlite or Kind.Postgres => "BIGINT", Kind.MySql => "BIGINT", _ => "BIGINT" },
        FieldTypes.Decimal => Provider == Kind.Sqlite ? "NUMERIC" : $"DECIMAL(24,{f.Scale})",
        FieldTypes.Date => Provider == Kind.Sqlite ? "TEXT" : "DATE",
        FieldTypes.DateTime => Provider switch { Kind.Sqlite => "TEXT", Kind.SqlServer => "DATETIME2", Kind.Postgres => "TIMESTAMP", _ => "DATETIME" },
        FieldTypes.Bool => Provider switch { Kind.MySql => "TINYINT(1)", Kind.SqlServer => "BIT", Kind.Postgres => "BOOLEAN", _ => "INTEGER" },
        _ => "TEXT"
    };

    public string SysDateTimeType => Provider switch { Kind.Sqlite => "TEXT", Kind.SqlServer => "DATETIME2", Kind.Postgres => "TIMESTAMP", _ => "DATETIME" };
    public string BigIntType => "BIGINT";
    public string VarChar(int n) => Provider switch { Kind.Sqlite => "TEXT", Kind.SqlServer => $"NVARCHAR({n})", _ => $"VARCHAR({n})" };

    public string CreateTableIfMissing(string table, string columnsSql) => Provider == Kind.SqlServer
        ? $"IF OBJECT_ID(N'{table}', N'U') IS NULL CREATE TABLE {Q(table)} ({columnsSql})"
        : $"CREATE TABLE IF NOT EXISTS {Q(table)} ({columnsSql})";

    public string AddColumn(string table, string column, string type) => Provider == Kind.SqlServer
        ? $"ALTER TABLE {Q(table)} ADD {Q(column)} {type}"
        : $"ALTER TABLE {Q(table)} ADD COLUMN {Q(column)} {type}";

    public string CreateUniqueIndex(string table, string column) => Provider switch
    {
        Kind.MySql => $"CREATE UNIQUE INDEX {Q("ux_" + table + "_" + column)} ON {Q(table)} ({Q(column)})",
        Kind.SqlServer => $"CREATE UNIQUE INDEX {Q("ux_" + table + "_" + column)} ON {Q(table)} ({Q(column)}) WHERE {Q(column)} IS NOT NULL",
        _ => $"CREATE UNIQUE INDEX IF NOT EXISTS {Q("ux_" + table + "_" + column)} ON {Q(table)} ({Q(column)})"
    };

    public string CreateIndex(string table, string column) => Provider switch
    {
        Kind.MySql => $"CREATE INDEX {Q("ix_" + table + "_" + column)} ON {Q(table)} ({Q(column)})",
        Kind.SqlServer => $"CREATE INDEX {Q("ix_" + table + "_" + column)} ON {Q(table)} ({Q(column)})",
        _ => $"CREATE INDEX IF NOT EXISTS {Q("ix_" + table + "_" + column)} ON {Q(table)} ({Q(column)})"
    };

    public string DropTable(string table) => $"DROP TABLE IF EXISTS {Q(table)}";

    /// <summary>分頁。SQL Server 的 OFFSET/FETCH 一定要有 ORDER BY，呼叫端保證有。</summary>
    public string Page(int offset, int size) => Provider == Kind.SqlServer
        ? $" OFFSET {offset} ROWS FETCH NEXT {size} ROWS ONLY"
        : $" LIMIT {size} OFFSET {offset}";

    /// <summary>不存在才新增（用主鍵以外的唯一組合判斷），已存在就什麼都不做；各資料庫都不會因重複而讓交易失敗。</summary>
    public string InsertIfMissing(string table, string[] columns, string[] paramNames, string[] keyColumns, string[] keyParams)
    {
        var cols = string.Join(", ", columns.Select(Q)); var vals = string.Join(", ", paramNames);
        switch (Provider)
        {
            case Kind.Sqlite: return $"INSERT OR IGNORE INTO {Q(table)} ({cols}) VALUES ({vals})";
            case Kind.MySql: return $"INSERT IGNORE INTO {Q(table)} ({cols}) VALUES ({vals})";
            case Kind.Postgres: return $"INSERT INTO {Q(table)} ({cols}) VALUES ({vals}) ON CONFLICT DO NOTHING";
            default:
                var where = string.Join(" AND ", keyColumns.Select((c, i) => $"{Q(c)} = {keyParams[i]}"));
                return $"IF NOT EXISTS (SELECT 1 FROM {Q(table)} WITH (UPDLOCK, HOLDLOCK) WHERE {where}) INSERT INTO {Q(table)} ({cols}) VALUES ({vals})";
        }
    }

    /// <summary>新增一列並取得自動編號。PostgreSQL／SQL Server 可在同一批次取回；SQLite／MySQL 要接著查。</summary>
    public (string Sql, bool ReturnsId) Insert(string table, IReadOnlyList<string> columns, IReadOnlyList<string> paramNames)
    {
        var cols = string.Join(", ", columns.Select(Q));
        var vals = string.Join(", ", paramNames);
        var body = columns.Count == 0 ? $"INSERT INTO {Q(table)} DEFAULT VALUES" : $"INSERT INTO {Q(table)} ({cols}) VALUES ({vals})";
        return Provider switch
        {
            Kind.Postgres => (columns.Count == 0 ? $"INSERT INTO {Q(table)} DEFAULT VALUES RETURNING {Q("id")}" : $"{body} RETURNING {Q("id")}", true),
            Kind.SqlServer => (body + "; SELECT CAST(SCOPE_IDENTITY() AS BIGINT)", true),
            _ => (body, false)
        };
    }

    public string LastIdQuery => Provider == Kind.MySql ? "SELECT LAST_INSERT_ID()" : "SELECT last_insert_rowid()";
}
