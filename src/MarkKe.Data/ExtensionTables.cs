using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;

namespace MarkKe.Data;

/// <summary>擴充模組建立自己資料表的輔助工具。</summary>
public static class ExtensionTables
{
    /// <summary>
    /// 資料庫裡還沒有這個 DbContext 的資料表時，把它們建起來；已經都在就什麼都不做（可每次啟動都呼叫）。
    /// 只處理「第一次建立」。之後欄位有變動（加欄位等）要自己寫升級語句，這個工具不會幫你改既有的表。
    /// 若部分資料表存在、部分不存在，視為需要人工處理，丟出例外。
    /// </summary>
    public static async Task<bool> EnsureCreatedAsync(DbContext db, CancellationToken ct = default)
    {
        var entityTypes = db.Model.GetEntityTypes().Where(t => t.GetTableName() is not null && !t.IsOwned()).ToList();
        if (entityTypes.Count == 0) return false;

        var existing = new List<string>();
        var missing = new List<string>();
        foreach (var et in entityTypes)
        {
            var exists = await TableExistsAsync(db, et.ClrType, ct);
            (exists ? existing : missing).Add(et.GetTableName()!);
        }
        if (missing.Count == 0) return false;
        if (existing.Count > 0)
            throw new InvalidOperationException($"資料表只存在一部分（已有：{string.Join(", ", existing)}；缺少：{string.Join(", ", missing)}），請手動補齊。");

        await db.GetService<IRelationalDatabaseCreator>().CreateTablesAsync(ct);
        return true;
    }

    private static async Task<bool> TableExistsAsync(DbContext db, Type clrType, CancellationToken ct)
    {
        try
        {
            var set = typeof(DbContext).GetMethods().First(m => m.Name == nameof(DbContext.Set) && m.GetParameters().Length == 0).MakeGenericMethod(clrType);
            var query = (IQueryable<object>)set.Invoke(db, null)!;
            await query.IgnoreQueryFilters().Take(1).ToListAsync(ct);
            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return false;
        }
    }
}
