using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using MarkKe.Common.Exceptions;
using MarkKe.Data;

namespace MarkKe.Generator;

public record DbTableInfo(string Name, string Comment);

public record DbColumnInfo(string Name, string JavaType, bool IsPk, bool IsIncrement, bool IsRequired, int Sort, string Comment);

/// <summary>
/// 讀取實際資料庫結構：SQLite 讀 PRAGMA；MySQL／MariaDB、SQL Server、PostgreSQL 讀 information_schema（目前資料庫／結構描述內的所有資料表）。
/// </summary>
public class DbSchemaReader
{
    private static readonly Regex Ident = new(@"^[A-Za-z_][A-Za-z0-9_]*$", RegexOptions.Compiled);
    private readonly MarkKeDbContext _db;

    public DbSchemaReader(MarkKeDbContext db) => _db = db;

    public bool IsSqlite => _db.Database.ProviderName?.Contains("Sqlite", StringComparison.OrdinalIgnoreCase) == true;

    private string Provider => _db.Database.ProviderName ?? "";
    public bool IsMySql => Provider.Contains("MySql", StringComparison.OrdinalIgnoreCase);
    public bool IsSqlServer => Provider.Contains("SqlServer", StringComparison.OrdinalIgnoreCase);
    public bool IsPostgres => Provider.Contains("Npgsql", StringComparison.OrdinalIgnoreCase) || Provider.Contains("Postgre", StringComparison.OrdinalIgnoreCase);
    /// <summary>可直接讀資料庫結構（SQLite、MySQL、SQL Server、PostgreSQL）；其他提供者只列出 EF 已對應的資料表。</summary>
    public bool CanReadSchema => IsSqlite || IsMySql || IsSqlServer || IsPostgres;

    public static bool IsValidIdentifier(string name) => Ident.IsMatch(name);

    public async Task<List<DbTableInfo>> ListTablesAsync()
    {
        if (IsMySql || IsSqlServer || IsPostgres) return await ListTablesInfoSchemaAsync();
        if (!IsSqlite)
            return _db.Model.GetEntityTypes().Select(e => e.GetTableName()).Where(n => !string.IsNullOrWhiteSpace(n))
                .Distinct().OrderBy(n => n).Select(n => new DbTableInfo(n!, n!)).ToList();

        var result = new List<DbTableInfo>();
        var conn = _db.Database.GetDbConnection();   // 共用連線：不可 Dispose，只關閉自己開啟的
        bool opened = await OpenAsync(conn);
        try
        {
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT name FROM sqlite_master WHERE type = 'table' AND name NOT LIKE 'sqlite_%' ORDER BY name";
            await using var rd = await cmd.ExecuteReaderAsync();
            while (await rd.ReadAsync()) result.Add(new DbTableInfo(rd.GetString(0), rd.GetString(0)));
        }
        finally { if (opened) await conn.CloseAsync(); }
        return result;
    }

    public async Task<List<DbColumnInfo>> ListColumnsAsync(string tableName)
    {
        if (!IsValidIdentifier(tableName)) throw new ServiceException($"不合法的資料表名稱：{tableName}");

        if (IsMySql || IsSqlServer || IsPostgres) return await ListColumnsInfoSchemaAsync(tableName);
        if (!IsSqlite)
        {
            var et = _db.Model.GetEntityTypes().FirstOrDefault(e => e.GetTableName() == tableName)
                ?? throw new ServiceException($"找不到資料表：{tableName}");
            int i = 1;
            return et.GetProperties().Select(p => new DbColumnInfo(
                p.GetColumnName() ?? p.Name, JavaTypeFromClr(p.ClrType), p.IsPrimaryKey(),
                p.ValueGenerated == Microsoft.EntityFrameworkCore.Metadata.ValueGenerated.OnAdd && p.IsPrimaryKey(),
                !p.IsNullable, i++, p.GetColumnName() ?? p.Name)).ToList();
        }

        var cols = new List<DbColumnInfo>();
        var raw = new List<(int Cid, string Name, string Type, bool NotNull, int Pk)>();
        var conn = _db.Database.GetDbConnection();
        bool opened = await OpenAsync(conn);
        try
        {
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = $"PRAGMA table_info(\"{tableName}\")";   // 名稱已通過白名單驗證
            await using var rd = await cmd.ExecuteReaderAsync();
            while (await rd.ReadAsync())
                raw.Add((rd.GetInt32(0), rd.GetString(1), rd.IsDBNull(2) ? "" : rd.GetString(2), rd.GetInt32(3) == 1, rd.GetInt32(5)));
        }
        finally { if (opened) await conn.CloseAsync(); }
        if (raw.Count == 0) throw new ServiceException($"找不到資料表：{tableName}");

        int pkCount = raw.Count(r => r.Pk > 0);
        foreach (var r in raw)
        {
            bool isPk = r.Pk > 0;
            bool inc = isPk && pkCount == 1 && r.Type.Equals("INTEGER", StringComparison.OrdinalIgnoreCase);
            cols.Add(new DbColumnInfo(r.Name, JavaTypeFromSql(r.Type), isPk, inc, r.NotNull || isPk, r.Cid + 1, r.Name));
        }
        return cols;
    }

    // 目前資料庫（MySQL）／目前結構描述（SQL Server 的預設 schema、PostgreSQL 的 current_schema）
    private string SchemaExpr => IsMySql ? "DATABASE()" : IsSqlServer ? "SCHEMA_NAME()" : "current_schema()";

    private async Task<List<DbTableInfo>> ListTablesInfoSchemaAsync()
    {
        var result = new List<DbTableInfo>();
        var conn = _db.Database.GetDbConnection();
        bool opened = await OpenAsync(conn);
        try
        {
            await using var cmd = conn.CreateCommand();
            // MySQL 資料表有註解欄位；其他資料庫沒有就用名稱當說明
            cmd.CommandText = IsMySql
                ? "SELECT table_name, table_comment FROM information_schema.tables WHERE table_schema = DATABASE() AND table_type = 'BASE TABLE' ORDER BY table_name"
                : $"SELECT table_name, table_name FROM information_schema.tables WHERE table_schema = {SchemaExpr} AND table_type = 'BASE TABLE' ORDER BY table_name";
            await using var rd = await cmd.ExecuteReaderAsync();
            while (await rd.ReadAsync())
            {
                var name = Convert.ToString(rd.GetValue(0)) ?? "";
                var comment = rd.IsDBNull(1) ? "" : Convert.ToString(rd.GetValue(1)) ?? "";
                result.Add(new DbTableInfo(name, string.IsNullOrWhiteSpace(comment) ? name : comment));
            }
        }
        finally { if (opened) await conn.CloseAsync(); }
        return result;
    }

    private async Task<List<DbColumnInfo>> ListColumnsInfoSchemaAsync(string tableName)
    {
        var cols = new List<DbColumnInfo>();
        var conn = _db.Database.GetDbConnection();
        bool opened = await OpenAsync(conn);
        try
        {
            await using var cmd = conn.CreateCommand();
            // 名稱已通過白名單驗證（只含英數與底線），直接放進語句；其餘條件都是資料庫內建函式
            string pk = $"SELECT 1 FROM information_schema.table_constraints tc JOIN information_schema.key_column_usage k ON k.constraint_name = tc.constraint_name AND k.table_schema = tc.table_schema AND k.table_name = tc.table_name WHERE tc.constraint_type = 'PRIMARY KEY' AND tc.table_schema = c.table_schema AND tc.table_name = c.table_name AND k.column_name = c.column_name";
            if (IsMySql)
                cmd.CommandText = $"SELECT column_name, data_type, is_nullable, ordinal_position, column_key, extra, column_comment FROM information_schema.columns c WHERE table_schema = DATABASE() AND table_name = '{tableName}' ORDER BY ordinal_position";
            else if (IsSqlServer)
                cmd.CommandText = $"SELECT column_name, data_type, is_nullable, ordinal_position, CASE WHEN EXISTS ({pk}) THEN 'PRI' ELSE '' END, CASE WHEN COLUMNPROPERTY(OBJECT_ID(c.table_schema + '.' + c.table_name), c.column_name, 'IsIdentity') = 1 THEN 'auto_increment' ELSE '' END, '' FROM information_schema.columns c WHERE table_schema = SCHEMA_NAME() AND table_name = '{tableName}' ORDER BY ordinal_position";
            else
                cmd.CommandText = $"SELECT column_name, data_type, is_nullable, ordinal_position, CASE WHEN EXISTS ({pk}) THEN 'PRI' ELSE '' END, CASE WHEN column_default LIKE 'nextval(%' OR is_identity = 'YES' THEN 'auto_increment' ELSE '' END, '' FROM information_schema.columns c WHERE table_schema = current_schema() AND table_name = '{tableName}' ORDER BY ordinal_position";
            await using var rd = await cmd.ExecuteReaderAsync();
            while (await rd.ReadAsync())
            {
                string S(int i) => rd.IsDBNull(i) ? "" : Convert.ToString(rd.GetValue(i)) ?? "";
                var name = S(0);
                bool isPk = S(4).Equals("PRI", StringComparison.OrdinalIgnoreCase);
                bool inc = isPk && S(5).Contains("auto_increment", StringComparison.OrdinalIgnoreCase);
                bool notNull = S(2).Equals("NO", StringComparison.OrdinalIgnoreCase);
                var comment = S(6);
                cols.Add(new DbColumnInfo(name, JavaTypeFromInfoSchema(S(1)), isPk, inc, notNull || isPk,
                    int.TryParse(S(3), out var ord) ? ord : cols.Count + 1, string.IsNullOrWhiteSpace(comment) ? name : comment));
            }
        }
        finally { if (opened) await conn.CloseAsync(); }
        if (cols.Count == 0) throw new ServiceException($"找不到資料表：{tableName}");
        return cols;
    }

    /// <summary>information_schema 的 data_type（不含長度）轉成產生器使用的型別。bigint → Long，其他整數 → Integer。</summary>
    public static string JavaTypeFromInfoSchema(string dataType)
    {
        var t = dataType.ToLowerInvariant();
        if (t is "bigint") return "Long";
        if (t is "int" or "integer" or "smallint" or "tinyint" or "mediumint" or "int4" or "int2") return "Integer";
        if (t is "bit" or "boolean" or "bool") return "Boolean";
        if (t is "float" or "double" or "real" or "double precision" or "float4" or "float8") return "Double";
        if (t is "decimal" or "numeric" or "money" or "smallmoney") return "BigDecimal";
        if (t.StartsWith("date") || t.StartsWith("time")) return "Date";
        return "String";
    }

    public static string JavaTypeFromSql(string sqlType)
    {
        var t = sqlType.ToUpperInvariant();
        if (t == "INTEGER" || t.Contains("BIGINT")) return "Long";
        if (t.Contains("INT")) return "Integer";
        if (t.Contains("BOOL")) return "Boolean";
        if (t.Contains("REAL") || t.Contains("FLOA") || t.Contains("DOUB")) return "Double";
        if (t.Contains("DEC") || t.Contains("NUM")) return "BigDecimal";
        if (t.Contains("DATE") || t.Contains("TIME")) return "Date";
        return "String";
    }

    public static string JavaTypeFromClr(Type type)
    {
        var t = Nullable.GetUnderlyingType(type) ?? type;
        if (t == typeof(long)) return "Long";
        if (t == typeof(int) || t == typeof(short) || t == typeof(byte)) return "Integer";
        if (t == typeof(bool)) return "Boolean";
        if (t == typeof(double) || t == typeof(float)) return "Double";
        if (t == typeof(decimal)) return "BigDecimal";
        if (t == typeof(DateTime) || t == typeof(DateTimeOffset)) return "Date";
        return "String";
    }

    private static async Task<bool> OpenAsync(System.Data.Common.DbConnection conn)
    {
        if (conn.State == System.Data.ConnectionState.Open) return false;
        await conn.OpenAsync();
        return true;
    }
}
