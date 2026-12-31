using Microsoft.EntityFrameworkCore;
using MarkKe.Common.Abstractions;
using MarkKe.Data.Entities;

namespace MarkKe.Data;

/// <summary>
/// 既有資料庫升級為多租戶：補 sys_tenant 資料表、各表的 tenant_id 欄位與索引，既有資料歸入預設租戶。
/// 專案以 EnsureCreated 建表（沒有 EF Migrations），EnsureCreated 不會修改已存在的資料表，所以這裡手動補。
/// 全新資料庫由 EnsureCreated 直接建好，這裡不會有任何動作。可重複執行。
/// </summary>
public static class TenantSchema
{
    public static async Task EnsureAsync(MarkKeDbContext db, CancellationToken ct = default)
    {
        if (!await ExistsAsync(db, "sys_tenant", "tenant_id", ct))
        {
            await db.Database.ExecuteSqlRawAsync(CreateTenantTableSql(db), ct);
            await db.Database.ExecuteSqlRawAsync(UniqueCodeIndexSql(db), ct);
        }

        // 登入原則表：舊資料庫沒有這張表（連 tenant_id 一起建好，下面的迴圈就會略過它）
        if (!await ExistsAsync(db, "sys_login_policy", "policy_id", ct))
        {
            await Execute(db, CreateLoginPolicyTableSql(db), ct);
            await Execute(db, "CREATE INDEX " + Quote(db, MarkKeDbContext.TenantIndexName("sys_login_policy"))
                + " ON " + Quote(db, "sys_login_policy") + " (" + Quote(db, "tenant_id") + ")", ct);
        }

        if (!await ExistsAsync(db, "sys_tenant", "db_connection", ct))
            await Execute(db, "ALTER TABLE " + Quote(db, "sys_tenant") + " ADD " + (db.Database.IsSqlServer() ? "" : "COLUMN ") + Quote(db, "db_connection") + " " + (db.Database.IsSqlServer() ? "NVARCHAR(1000)" : "VARCHAR(1000)") + " NULL", ct);

        foreach (var table in MarkKeDbContext.TenantScopedTables)
        {
            if (await ExistsAsync(db, table, "tenant_id", ct)) continue;   // 新資料庫或已升級過

            await Execute(db, "ALTER TABLE " + Quote(db, table) + " ADD " + (db.Database.IsSqlServer() ? "" : "COLUMN ")
                + Quote(db, "tenant_id") + " BIGINT NOT NULL DEFAULT " + TenantConstants.DefaultTenantId, ct);
            await Execute(db, "CREATE INDEX " + Quote(db, MarkKeDbContext.TenantIndexName(table))
                + " ON " + Quote(db, table) + " (" + Quote(db, "tenant_id") + ")", ct);
        }

        // 排程工作本身是平台共用的，不做租戶過濾，只多一個「執行租戶」欄位
        if (!await ExistsAsync(db, "sys_job", "tenant_id", ct))
            await Execute(db, "ALTER TABLE " + Quote(db, "sys_job") + " ADD " + (db.Database.IsSqlServer() ? "" : "COLUMN ")
                + Quote(db, "tenant_id") + " BIGINT NOT NULL DEFAULT " + TenantConstants.DefaultTenantId, ct);

        if (!await db.SysTenants.AnyAsync(ct))
            await InsertDefaultTenantAsync(db, ct);
    }

    private static async Task InsertDefaultTenantAsync(MarkKeDbContext db, CancellationToken ct)
    {
        var tenant = new SysTenant
        {
            TenantId = TenantConstants.DefaultTenantId,
            TenantCode = TenantConstants.DefaultTenantCode,
            TenantName = "預設租戶",
            Status = "0",
            CreateBy = "admin",
            CreateTime = DateTime.UtcNow,
            Remark = "既有資料與單租戶部署使用的租戶，請勿刪除"
        };

        if (db.Database.IsSqlServer())
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            await db.Database.ExecuteSqlRawAsync("SET IDENTITY_INSERT [sys_tenant] ON;", ct);
            db.SysTenants.Add(tenant);
            await db.SaveChangesAsync(ct);
            await db.Database.ExecuteSqlRawAsync("SET IDENTITY_INSERT [sys_tenant] OFF;", ct);
            await tx.CommitAsync(ct);
        }
        else
        {
            db.SysTenants.Add(tenant);
            await db.SaveChangesAsync(ct);
            // PostgreSQL：明確指定了編號，序列不會跟著前進，要手動對齊，否則下一個新租戶會與預設租戶撞編號
            if (db.Database.IsNpgsql())
                await db.Database.ExecuteSqlRawAsync(
                    "SELECT setval(pg_get_serial_sequence('sys_tenant', 'tenant_id'), (SELECT MAX(tenant_id) FROM sys_tenant))", ct);
        }
    }

    // 以下只接受程式內寫死的資料表／欄位名稱（Quote 會再驗證格式），無法以參數傳入識別字。
    private static string Quote(MarkKeDbContext db, string name)
    {
        if (!System.Text.RegularExpressions.Regex.IsMatch(name, "^[A-Za-z_][A-Za-z0-9_]*$"))
            throw new ArgumentException($"不合法的識別字：{name}", nameof(name));
        if (db.Database.IsSqlServer()) return "[" + name + "]";
        if (db.Database.ProviderName?.Contains("MySql", StringComparison.OrdinalIgnoreCase) == true) return "`" + name + "`";
        return "\"" + name + "\"";
    }

#pragma warning disable EF1002, EF1003 // 識別字已通過 Quote 的格式驗證
    private static Task Execute(MarkKeDbContext db, string sql, CancellationToken ct)
        => db.Database.ExecuteSqlRawAsync(sql, ct);

    /// <summary>以「查一次看會不會出錯」判斷欄位／資料表是否存在，四種資料庫通用。</summary>
    private static async Task<bool> ExistsAsync(MarkKeDbContext db, string table, string column, CancellationToken ct)
    {
        try
        {
            await db.Database.ExecuteSqlRawAsync("SELECT " + Quote(db, column) + " FROM " + Quote(db, table) + " WHERE 1 = 0", ct);
            return true;
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            return false;
        }
    }
#pragma warning restore EF1002, EF1003

    private static string CreateTenantTableSql(MarkKeDbContext db)
    {
        // 型別與 EF 對 SysTenant 的對應一致（含 BaseEntity 的稽核欄位）
        var db_ = db.Database;
        string Str(int n) => db_.IsSqlite() ? "TEXT" : db_.IsSqlServer() ? $"NVARCHAR({n})" : $"VARCHAR({n})";
        var time = db_.IsSqlite() ? "TEXT" : db_.IsSqlServer() ? "DATETIME2" : db_.IsNpgsql() ? "TIMESTAMP WITH TIME ZONE" : "DATETIME(6)";
        var id = db_.IsSqlite() ? "INTEGER NOT NULL PRIMARY KEY AUTOINCREMENT"
               : db_.IsSqlServer() ? "BIGINT NOT NULL IDENTITY(1,1) PRIMARY KEY"
               : db_.IsNpgsql() ? "BIGINT GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY"
               : "BIGINT NOT NULL AUTO_INCREMENT PRIMARY KEY";

        string C(string n) => Quote(db, n);
        return $"CREATE TABLE {C("sys_tenant")} ("
             + $"{C("tenant_id")} {id}, "
             + $"{C("tenant_code")} {Str(32)} NOT NULL, "
             + $"{C("tenant_name")} {Str(100)} NOT NULL, "
             + $"{C("status")} {Str(1)} NOT NULL, "
             + $"{C("expire_time")} {time} NULL, "
             + $"{C("create_by")} {Str(64)} NULL, {C("create_time")} {time} NULL, "
             + $"{C("update_by")} {Str(64)} NULL, {C("update_time")} {time} NULL, "
             + $"{C("remark")} {Str(500)} NULL)";
    }

    private static string CreateLoginPolicyTableSql(MarkKeDbContext db)
    {
        var db_ = db.Database;
        string Str(int n) => db_.IsSqlite() ? "TEXT" : db_.IsSqlServer() ? $"NVARCHAR({n})" : $"VARCHAR({n})";
        var time = db_.IsSqlite() ? "TEXT" : db_.IsSqlServer() ? "DATETIME2" : db_.IsNpgsql() ? "TIMESTAMP WITH TIME ZONE" : "DATETIME(6)";
        var id = db_.IsSqlite() ? "INTEGER NOT NULL PRIMARY KEY AUTOINCREMENT"
               : db_.IsSqlServer() ? "BIGINT NOT NULL IDENTITY(1,1) PRIMARY KEY"
               : db_.IsNpgsql() ? "BIGINT GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY"
               : "BIGINT NOT NULL AUTO_INCREMENT PRIMARY KEY";
        string C(string n) => Quote(db, n);
        return $"CREATE TABLE {C("sys_login_policy")} ("
             + $"{C("policy_id")} {id}, "
             + $"{C("tenant_id")} BIGINT NOT NULL DEFAULT {TenantConstants.DefaultTenantId}, "
             + $"{C("policy_json")} {Str(4000)} NOT NULL, "
             + $"{C("create_by")} {Str(64)} NULL, {C("create_time")} {time} NULL, "
             + $"{C("update_by")} {Str(64)} NULL, {C("update_time")} {time} NULL, "
             + $"{C("remark")} {Str(500)} NULL)";
    }

    private static string UniqueCodeIndexSql(MarkKeDbContext db)
        => "CREATE UNIQUE INDEX " + Quote(db, "IX_sys_tenant_TenantCode") + " ON " + Quote(db, "sys_tenant") + " (" + Quote(db, "tenant_code") + ")";
}
