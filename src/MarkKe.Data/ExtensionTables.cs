using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.EntityFrameworkCore.Storage;

namespace MarkKe.Data;

/// <summary>擴充模組維護自己資料表的輔助工具。</summary>
public static class ExtensionTables
{
    /// <summary>
    /// 讓資料庫的結構「補齊」到與模組目前的實體模型一致：缺少的資料表建起來、既有資料表缺少的欄位加上去。
    /// 每次啟動都可以呼叫，沒有差異就什麼都不做。回傳 true 表示有做了變更。
    ///
    /// 只做「新增」：不會刪除、改名或變更欄位型別，也不會替既有資料表補索引（這些有資料風險，需要自己寫升級語句）。
    /// 新增的必填欄位會用型別預設值（數字 0、布林 false、字串空字串）填入既有資料列。
    /// 建立語法由 EF 依目前設定的資料庫（SQLite、MySQL、SQL Server、PostgreSQL）產生。
    /// </summary>
    public static async Task<bool> EnsureCreatedAsync(DbContext db, CancellationToken ct = default)
        => (await SyncSchemaAsync(db, ct)).Count > 0;

    /// <summary>同 <see cref="EnsureCreatedAsync"/>，回傳實際執行的語句（供記錄或測試）。</summary>
    public static async Task<IReadOnlyList<string>> SyncSchemaAsync(DbContext db, CancellationToken ct = default)
    {
        var entityTypes = db.Model.GetEntityTypes().Where(t => t.GetTableName() is not null && !t.IsOwned()).ToList();
        if (entityTypes.Count == 0) return [];

        var model = db.GetService<IDesignTimeModel>().Model;
        // 與「空資料庫」比對，得到建立所有資料表的操作；再依資料庫實際狀態挑出需要的部分。
        var allCreates = db.GetService<IMigrationsModelDiffer>().GetDifferences(null, model.GetRelationalModel());
        var createTables = allCreates.OfType<CreateTableOperation>().ToList();

        var missingTables = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var ops = new List<MigrationOperation>();
        foreach (var et in entityTypes)
        {
            var table = et.GetTableName()!;
            if (await TableExistsAsync(db, et.ClrType, ct)) continue;
            missingTables.Add(table);
        }
        // 整張表缺少：建表（含索引）
        ops.AddRange(allCreates.Where(o => o is EnsureSchemaOperation
            || o is CreateTableOperation c && missingTables.Contains(c.Name)
            || o is CreateIndexOperation i && missingTables.Contains(i.Table)));

        // 表在、欄位缺少：加欄位
        foreach (var create in createTables.Where(c => !missingTables.Contains(c.Name)))
        {
            // 啟動時每次都會檢查：先用一次查詢確認整張表的欄位都在，通常就此結束；有缺才逐欄找出來
            if (await ColumnsExistAsync(db, create.Name, create.Schema, create.Columns.Select(c => c.Name), ct)) continue;
            foreach (var col in create.Columns)
            {
                if (await ColumnExistsAsync(db, create.Name, create.Schema, col.Name, ct)) continue;
                if (!col.IsNullable && col.DefaultValue is null && col.DefaultValueSql is null && col.ComputedColumnSql is null)
                    col.DefaultValue = DefaultFor(col.ClrType);
                ops.Add(col);
            }
        }
        if (ops.Count == 0 || ops.All(o => o is EnsureSchemaOperation)) return [];

        var commands = db.GetService<IMigrationsSqlGenerator>().Generate(ops, model);
        var executor = db.GetService<IMigrationCommandExecutor>();
        await executor.ExecuteNonQueryAsync(commands, db.GetService<IRelationalConnection>(), ct);
        return commands.Select(c => c.CommandText).ToList();
    }

    private static object? DefaultFor(Type type)
    {
        type = Nullable.GetUnderlyingType(type) ?? type;
        if (type == typeof(string)) return "";
        if (type == typeof(byte[])) return Array.Empty<byte>();
        return type.IsValueType ? Activator.CreateInstance(type) : null;
    }

    private static async Task<bool> TableExistsAsync(DbContext db, Type clrType, CancellationToken ct)
    {
        try
        {
            var set = typeof(DbContext).GetMethods().First(m => m.Name == nameof(DbContext.Set) && m.GetParameters().Length == 0).MakeGenericMethod(clrType);
            var query = (IQueryable<object>)set.Invoke(db, null)!;
            await query.IgnoreQueryFilters().Take(1).Select(_ => 1).ToListAsync(ct);
            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return false;
        }
    }

    private static Task<bool> ColumnExistsAsync(DbContext db, string table, string? schema, string column, CancellationToken ct)
        => ColumnsExistAsync(db, table, schema, [column], ct);

    private static async Task<bool> ColumnsExistAsync(DbContext db, string table, string? schema, IEnumerable<string> columns, CancellationToken ct)
    {
        var helper = db.GetService<ISqlGenerationHelper>();
        var sql = $"SELECT {string.Join(", ", columns.Select(helper.DelimitIdentifier))} FROM {helper.DelimitIdentifier(table, schema)} WHERE 1 = 0";
        try
        {
#pragma warning disable EF1002 // 識別字來自 EF 模型並已加引號，沒有使用者輸入
            await db.Database.ExecuteSqlRawAsync(sql, ct);
#pragma warning restore EF1002
            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return false;
        }
    }
}
