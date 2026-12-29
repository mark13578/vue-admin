using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using MarkKe.Common.Exceptions;
using MarkKe.Data;

namespace MarkKe.Generator;

public record DbTableInfo(string Name, string Comment);

public record DbColumnInfo(string Name, string JavaType, bool IsPk, bool IsIncrement, bool IsRequired, int Sort, string Comment);

/// <summary>
/// 讀取實際資料庫結構。SQLite 直接讀 PRAGMA；其他提供者退而使用 EF 模型中心的資訊（僅限已對應實體的資料表）。
/// </summary>
public class DbSchemaReader
{
    private static readonly Regex Ident = new(@"^[A-Za-z_][A-Za-z0-9_]*$", RegexOptions.Compiled);
    private readonly MarkKeDbContext _db;

    public DbSchemaReader(MarkKeDbContext db) => _db = db;

    public bool IsSqlite => _db.Database.ProviderName?.Contains("Sqlite", StringComparison.OrdinalIgnoreCase) == true;

    public static bool IsValidIdentifier(string name) => Ident.IsMatch(name);

    public async Task<List<DbTableInfo>> ListTablesAsync()
    {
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
