using System.Data;
using System.Data.Common;
using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging;
using MarkKe.Common.Exceptions;

namespace MarkKe.Dynamic;

public class ListQuery
{
    /// <summary>欄位名 → 搜尋值。範圍搜尋用 <c>欄位_from</c>／<c>欄位_to</c>。</summary>
    public Dictionary<string, string> Filters { get; set; } = new();
    public string? OrderBy { get; set; }
    public bool Asc { get; set; }
    public int PageNum { get; set; } = 1;
    public int PageSize { get; set; } = 10;
    /// <summary>不分頁（樹表、明細）。</summary>
    public bool All { get; set; }
    public long? MasterId { get; set; }
}

/// <summary>實體資料表的建立、補齊與增刪改查。所有識別字都來自已驗證的設計（小寫英數底線），值一律用參數，沒有 SQL 注入面。</summary>
public class DynamicStore
{
    private readonly DynamicDbContext _db;
    private readonly ILogger<DynamicStore> _log;
    public SqlDialect Dialect { get; }

    public DynamicStore(DynamicDbContext db, ILogger<DynamicStore> log)
    {
        _db = db; _log = log;
        Dialect = SqlDialect.FromProviderName(db.Database.ProviderName);
    }

    // ------------------------------------------------------------ 資料表
    private static List<(string Name, Func<SqlDialect, string> Type)> SystemCols(FormDef def)
    {
        var l = new List<(string, Func<SqlDialect, string>)>
        {
            (SystemColumns.CreateBy, d => d.VarChar(64)), (SystemColumns.CreateTime, d => d.SysDateTimeType),
            (SystemColumns.UpdateBy, d => d.VarChar(64)), (SystemColumns.UpdateTime, d => d.SysDateTimeType)
        };
        if (def.Kind == FormKinds.Tree) l.Add((SystemColumns.ParentId, d => d.BigIntType));
        if (def.Kind == FormKinds.Detail) l.Add((SystemColumns.MasterId, d => d.BigIntType));
        if (!string.IsNullOrWhiteSpace(def.WorkflowCode)) { l.Add((SystemColumns.WfInstanceId, d => d.BigIntType)); l.Add((SystemColumns.WfStatus, d => d.VarChar(20))); }
        return l;
    }

    /// <summary>建立資料表；已存在就只補上缺少的欄位與索引（不刪、不改既有欄位）。</summary>
    public async Task EnsureTableAsync(FormDef def, string table, CancellationToken ct = default)
    {
        var d = Dialect;
        var cols = new List<string> { $"{d.Q(SystemColumns.Id)} {d.PrimaryKey}" };
        foreach (var (n, t) in SystemCols(def)) cols.Add($"{d.Q(n)} {t(d)}");
        foreach (var f in def.Fields) cols.Add($"{d.Q(f.Name)} {d.ColumnType(f)}");
        await ExecAsync(d.CreateTableIfMissing(table, string.Join(", ", cols)), null, ct);

        var existing = await ColumnNamesAsync(table, ct);
        var pending = new List<(string, string)>();
        void Add(string name, string type) { if (!existing.Contains(name)) pending.Add((name, type)); }
        foreach (var (n, t) in SystemCols(def)) Add(n, t(d));
        foreach (var f in def.Fields) Add(f.Name, d.ColumnType(f));
        foreach (var (n, t) in pending) { await ExecAsync(d.AddColumn(table, n, t), null, ct); _log.LogInformation("描述式表單 {Table} 新增欄位 {Column}", table, n); }

        foreach (var f in def.Fields.Where(f => f.Unique || f.Type == FieldTypes.Serial)) await TryIndexAsync(d.CreateUniqueIndex(table, f.Name), ct);
        if (def.Kind == FormKinds.Detail) await TryIndexAsync(d.CreateIndex(table, SystemColumns.MasterId), ct);
        if (def.Kind == FormKinds.Tree) await TryIndexAsync(d.CreateIndex(table, SystemColumns.ParentId), ct);
        if (!string.IsNullOrWhiteSpace(def.WorkflowCode)) await TryIndexAsync(d.CreateIndex(table, SystemColumns.WfInstanceId), ct);
    }

    private async Task TryIndexAsync(string sql, CancellationToken ct)
    {
        // MySQL 沒有 IF NOT EXISTS：已存在時會報錯，視為已完成
        try { await ExecAsync(sql, null, ct); }
        catch (DbException ex) when (ex.Message.Contains("exist", StringComparison.OrdinalIgnoreCase) || ex.Message.Contains("Duplicate key name", StringComparison.OrdinalIgnoreCase)) { }
    }

    public async Task<HashSet<string>> ColumnNamesAsync(string table, CancellationToken ct = default)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var conn = await OpenAsync(ct);
        await using var cmd = Cmd(conn, $"SELECT * FROM {Dialect.Q(table)} WHERE 1 = 0", null);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        for (var i = 0; i < r.FieldCount; i++) set.Add(r.GetName(i));
        return set;
    }

    public Task DropTableAsync(string table, CancellationToken ct = default) => ExecAsync(Dialect.DropTable(table), null, ct);

    public async Task<bool> TableExistsAsync(string table, CancellationToken ct = default)
    {
        try { await ColumnNamesAsync(table, ct); return true; } catch (DbException) { return false; }
    }

    // ------------------------------------------------------------ 查詢
    public async Task<(List<Dictionary<string, object?>> Rows, long Total)> ListAsync(FormDef def, string table, ListQuery q, CancellationToken ct = default)
    {
        var ps = new List<object?>();
        var where = new List<string>();
        string P(object? v) { ps.Add(v); return "@p" + (ps.Count - 1); }
        var d = Dialect;

        foreach (var f in def.Fields.Where(f => f.InSearch))
        {
            var isRange = f.SearchMode == "range" || (f.SearchMode == "" && (f.Type == FieldTypes.Date || f.Type == FieldTypes.DateTime));
            if (isRange)
            {
                if (q.Filters.TryGetValue(f.Name + "_from", out var from) && !string.IsNullOrWhiteSpace(from)) where.Add($"{d.Q(f.Name)} >= {P(SearchValue(f, from, false))}");
                if (q.Filters.TryGetValue(f.Name + "_to", out var to) && !string.IsNullOrWhiteSpace(to)) where.Add($"{d.Q(f.Name)} <= {P(SearchValue(f, to, true))}");
                continue;
            }
            if (!q.Filters.TryGetValue(f.Name, out var val) || string.IsNullOrWhiteSpace(val)) continue;
            if (f.SearchMode == "like" || (f.SearchMode == "" && f.Type is FieldTypes.String or FieldTypes.Text)) where.Add($"{d.Q(f.Name)} LIKE {P("%" + EscapeLike(val.Trim()) + "%")} ESCAPE '!'");
            else where.Add($"{d.Q(f.Name)} = {P(SearchValue(f, val, false))}");
        }
        if (q.MasterId is { } mid) where.Add($"{d.Q(SystemColumns.MasterId)} = {P(mid)}");
        var whereSql = where.Count > 0 ? " WHERE " + string.Join(" AND ", where) : "";

        var total = Convert.ToInt64(await ScalarAsync($"SELECT COUNT(*) FROM {d.Q(table)}{whereSql}", ps, ct) ?? 0L, CultureInfo.InvariantCulture);

        var order = def.Kind == FormKinds.Tree ? $"{d.Q(SystemColumns.ParentId)}, {d.Q(SystemColumns.Id)}" : $"{d.Q(SystemColumns.Id)} {(q.Asc ? "ASC" : "DESC")}";
        var sortField = def.Fields.FirstOrDefault(f => f.Sortable && f.Name == q.OrderBy);
        if (sortField is not null) order = $"{d.Q(sortField.Name)} {(q.Asc ? "ASC" : "DESC")}, {d.Q(SystemColumns.Id)} DESC";
        var sql = $"SELECT * FROM {d.Q(table)}{whereSql} ORDER BY {order}";
        if (!q.All) { var size = Math.Clamp(q.PageSize, 1, 500); sql += d.Page((Math.Max(q.PageNum, 1) - 1) * size, size); }
        return (await QueryAsync(def, sql, ps, ct), total);
    }

    private static string EscapeLike(string s) => s.Replace("!", "!!").Replace("%", "!%").Replace("_", "!_");

    private static object SearchValue(FieldDef f, string raw, bool endOfDay)
    {
        try
        {
            if (f.Type == FieldTypes.Date) return Convert.ToDateTime(Values.Coerce(new FieldDef { Label = f.Label, Type = FieldTypes.Date }, raw));
            if (f.Type == FieldTypes.DateTime)
            {
                var dt = Convert.ToDateTime(Values.Coerce(new FieldDef { Label = f.Label, Type = FieldTypes.DateTime }, raw));
                return endOfDay && raw.Trim().Length <= 10 ? dt.Date.AddDays(1).AddSeconds(-1) : dt;
            }
            if (f.Type is FieldTypes.Int or FieldTypes.User or FieldTypes.Dept || f.Type == FieldTypes.Decimal || f.Type == FieldTypes.Bool) return Values.Coerce(new FieldDef { Label = f.Label, Type = f.Type, Scale = Math.Max(f.Scale, 8) }, raw)!;
        }
        catch (ServiceException) { throw new ServiceException($"搜尋條件「{f.Label}」格式不正確"); }
        return raw.Trim();
    }

    public async Task<Dictionary<string, object?>?> GetAsync(FormDef def, string table, long id, CancellationToken ct = default)
        => (await QueryAsync(def, $"SELECT * FROM {Dialect.Q(table)} WHERE {Dialect.Q(SystemColumns.Id)} = @p0", [id], ct)).FirstOrDefault();

    public Task<List<Dictionary<string, object?>>> ByMasterAsync(FormDef def, string table, long masterId, CancellationToken ct = default)
        => QueryAsync(def, $"SELECT * FROM {Dialect.Q(table)} WHERE {Dialect.Q(SystemColumns.MasterId)} = @p0 ORDER BY {Dialect.Q(SystemColumns.Id)}", [masterId], ct);

    public async Task<bool> ExistsAsync(string table, string column, object? value, long? exceptId, CancellationToken ct = default)
    {
        var ps = new List<object?> { value };
        var sql = $"SELECT COUNT(*) FROM {Dialect.Q(table)} WHERE {Dialect.Q(column)} = @p0";
        if (exceptId is { } id) { ps.Add(id); sql += $" AND {Dialect.Q(SystemColumns.Id)} <> @p1"; }
        return Convert.ToInt64(await ScalarAsync(sql, ps, ct) ?? 0L, CultureInfo.InvariantCulture) > 0;
    }

    /// <summary>取下一個流水號（與呼叫端同一個交易，儲存失敗就一起回復，不會跳號；同時有人取號時會排隊）。</summary>
    public async Task<long> NextSerialAsync(long tenantId, string formCode, string field, string scopeKey, CancellationToken ct = default)
    {
        const string T = "dyn_serial";
        var d = Dialect;
        var key = new object?[] { tenantId, formCode, field, scopeKey };
        var where = $"{d.Q("tenant_id")} = @p0 AND {d.Q("form_code")} = @p1 AND {d.Q("field")} = @p2 AND {d.Q("scope_key")} = @p3";
        if (d.Provider == SqlDialect.Kind.MySql)
        {
            // MySQL：單一語句直接取得列鎖。先 INSERT IGNORE 再 UPDATE 會讓多人同時取號時互相等待，InnoDB 判定死結（實測）
            await ExecAsync($"INSERT INTO {d.Q(T)} ({d.Q("tenant_id")}, {d.Q("form_code")}, {d.Q("field")}, {d.Q("scope_key")}, {d.Q("seq_no")}) VALUES (@p0, @p1, @p2, @p3, 1) ON DUPLICATE KEY UPDATE {d.Q("seq_no")} = {d.Q("seq_no")} + 1", key, ct);
            return Convert.ToInt64(await ScalarAsync($"SELECT {d.Q("seq_no")} FROM {d.Q(T)} WHERE {where}", key, ct) ?? 0L, CultureInfo.InvariantCulture);
        }
        await ExecAsync(d.InsertIfMissing(T, ["tenant_id", "form_code", "field", "scope_key", "seq_no"], ["@p0", "@p1", "@p2", "@p3", "@p4"], ["tenant_id", "form_code", "field", "scope_key"], ["@p0", "@p1", "@p2", "@p3"]), [.. key, 0L], ct);
        await ExecAsync($"UPDATE {d.Q(T)} SET {d.Q("seq_no")} = {d.Q("seq_no")} + 1 WHERE {where}", key, ct);
        return Convert.ToInt64(await ScalarAsync($"SELECT {d.Q("seq_no")} FROM {d.Q(T)} WHERE {where}", key, ct) ?? 0L, CultureInfo.InvariantCulture);
    }

    public async Task<long?> FindIdAsync(string table, string column, object? value, CancellationToken ct = default)
    {
        var v = await ScalarAsync($"SELECT {Dialect.Q(SystemColumns.Id)} FROM {Dialect.Q(table)} WHERE {Dialect.Q(column)} = @p0 ORDER BY {Dialect.Q(SystemColumns.Id)}" + Dialect.Page(0, 1), [value], ct);
        return v is null or DBNull ? null : Convert.ToInt64(v, CultureInfo.InvariantCulture);
    }

    public async Task<long> CountChildrenAsync(string table, long parentId, CancellationToken ct = default)
        => Convert.ToInt64(await ScalarAsync($"SELECT COUNT(*) FROM {Dialect.Q(table)} WHERE {Dialect.Q(SystemColumns.ParentId)} = @p0", [parentId], ct) ?? 0L, CultureInfo.InvariantCulture);

    // ------------------------------------------------------------ 寫入（values 的鍵是資料庫欄位名，值已轉成型別）
    public async Task<long> InsertAsync(string table, Dictionary<string, object?> values, CancellationToken ct = default)
    {
        var cols = values.Keys.ToList();
        var names = cols.Select((_, i) => "@p" + i).ToList();
        var (sql, returnsId) = Dialect.Insert(table, cols, names);
        var ps = cols.Select(c => values[c]).ToList();
        if (returnsId) return Convert.ToInt64(await ScalarAsync(sql, ps, ct), CultureInfo.InvariantCulture);
        var conn = await OpenAsync(ct);
        await using (var cmd = Cmd(conn, sql, ps)) await cmd.ExecuteNonQueryAsync(ct);
        await using var idCmd = Cmd(conn, Dialect.LastIdQuery, null);
        return Convert.ToInt64(await idCmd.ExecuteScalarAsync(ct), CultureInfo.InvariantCulture);
    }

    public async Task UpdateAsync(string table, long id, Dictionary<string, object?> values, CancellationToken ct = default)
    {
        if (values.Count == 0) return;
        var cols = values.Keys.ToList();
        var set = string.Join(", ", cols.Select((c, i) => $"{Dialect.Q(c)} = @p{i}"));
        var ps = cols.Select(c => values[c]).ToList(); ps.Add(id);
        await ExecAsync($"UPDATE {Dialect.Q(table)} SET {set} WHERE {Dialect.Q(SystemColumns.Id)} = @p{cols.Count}", ps, ct);
    }

    public Task DeleteAsync(string table, IReadOnlyList<long> ids, CancellationToken ct = default)
    {
        if (ids.Count == 0) return Task.CompletedTask;
        var ps = ids.Cast<object?>().ToList();
        return ExecAsync($"DELETE FROM {Dialect.Q(table)} WHERE {Dialect.Q(SystemColumns.Id)} IN ({string.Join(", ", ps.Select((_, i) => "@p" + i))})", ps, ct);
    }

    public Task DeleteByMasterAsync(string table, long masterId, CancellationToken ct = default)
        => ExecAsync($"DELETE FROM {Dialect.Q(table)} WHERE {Dialect.Q(SystemColumns.MasterId)} = @p0", [masterId], ct);

    // ------------------------------------------------------------ 底層
    private async Task<DbConnection> OpenAsync(CancellationToken ct)
    {
        var conn = _db.Database.GetDbConnection();
        if (conn.State != ConnectionState.Open) await conn.OpenAsync(ct);
        return conn;
    }

    private DbCommand Cmd(DbConnection conn, string sql, IReadOnlyList<object?>? ps)
    {
        var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        var tx = _db.Database.CurrentTransaction?.GetDbTransaction();
        if (tx is not null) cmd.Transaction = tx;
        if (ps is not null)
            for (var i = 0; i < ps.Count; i++)
            {
                var p = cmd.CreateParameter();
                p.ParameterName = "@p" + i;
                p.Value = ps[i] ?? DBNull.Value;
                cmd.Parameters.Add(p);
            }
        return cmd;
    }

    private async Task ExecAsync(string sql, IReadOnlyList<object?>? ps, CancellationToken ct)
    {
        var conn = await OpenAsync(ct);
        await using var cmd = Cmd(conn, sql, ps);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    private async Task<object?> ScalarAsync(string sql, IReadOnlyList<object?>? ps, CancellationToken ct)
    {
        var conn = await OpenAsync(ct);
        await using var cmd = Cmd(conn, sql, ps);
        var v = await cmd.ExecuteScalarAsync(ct);
        return v is DBNull ? null : v;
    }

    private async Task<List<Dictionary<string, object?>>> QueryAsync(FormDef def, string sql, IReadOnlyList<object?>? ps, CancellationToken ct)
    {
        var conn = await OpenAsync(ct);
        await using var cmd = Cmd(conn, sql, ps);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var rows = new List<Dictionary<string, object?>>();
        var names = Enumerable.Range(0, r.FieldCount).Select(r.GetName).ToArray();
        while (await r.ReadAsync(ct))
        {
            var row = new Dictionary<string, object?>(names.Length);
            for (var i = 0; i < names.Length; i++) row[names[i]] = Values.FromDb(def.Field(names[i]), names[i], r.GetValue(i));
            rows.Add(row);
        }
        return rows;
    }

    public Task<Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction> BeginAsync(CancellationToken ct = default) => _db.Database.BeginTransactionAsync(ct);
    public bool InTransaction => _db.Database.CurrentTransaction is not null;
}
