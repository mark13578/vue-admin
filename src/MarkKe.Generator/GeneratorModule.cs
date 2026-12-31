using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using MarkKe.Common.Core.Page;
using MarkKe.Common.Exceptions;
using MarkKe.Data;
using MarkKe.Data.Entities;

namespace MarkKe.Generator;

public class GenTableService
{
    private static readonly string[] BaseColumns = { "create_by", "create_time", "update_by", "update_time" };
    private static readonly string[] OptionKeys = { "treeCode", "treeName", "treeParentCode", "parentMenuId" };

    // 建表語句：只接受單一 CREATE TABLE，且不得是 CTAS
    private static readonly Regex CreateTableRx = new(
        @"^\s*create\s+table\s+(?:if\s+not\s+exists\s+)?(?:""([A-Za-z_]\w*)""|`([A-Za-z_]\w*)`|\[([A-Za-z_]\w*)\]|([A-Za-z_]\w*))\s*\(",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private readonly MarkKeDbContext _db;
    private readonly DbSchemaReader _schema;
    private readonly IConfiguration _config;

    public GenTableService(MarkKeDbContext db, DbSchemaReader schema, IConfiguration config)
    {
        _db = db;
        _schema = schema;
        _config = config;
    }

    // ------------------------------------------------------------------ 查詢
    public async Task<TableDataInfo> SelectGenTablePageAsync(GenTable query, PageQuery page)
    {
        var q = _db.GenTables.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(query.TableName)) q = q.Where(t => t.TableName.Contains(query.TableName));
        if (!string.IsNullOrWhiteSpace(query.TableComment)) q = q.Where(t => t.TableComment.Contains(query.TableComment));

        var total = await q.CountAsync();
        var rows = await q.OrderByDescending(t => t.TableId)
            .Skip((Math.Max(1, page.PageNum) - 1) * Math.Max(1, page.PageSize))
            .Take(Math.Max(1, page.PageSize))
            .ToListAsync();
        return new TableDataInfo(rows, total);
    }

    /// <summary>全部已匯入的表（含欄位）：前端「子表關聯欄位」下拉要從這裡取欄位。</summary>
    public async Task<List<GenTable>> SelectAllAsync()
    {
        var tables = await _db.GenTables.AsNoTracking().OrderBy(t => t.TableId).ToListAsync();
        var cols = await _db.GenTableColumns.AsNoTracking().OrderBy(c => c.Sort).ToListAsync();
        var byTable = cols.ToLookup(c => c.TableId);
        foreach (var t in tables) t.Columns = byTable[t.TableId].ToList();
        return tables;
    }

    /// <summary>資料庫中尚未匯入的資料表（排除產生器自己的 gen_ 表）。</summary>
    public async Task<TableDataInfo> SelectDbTableListAsync(string? tableName, string? tableComment, PageQuery page)
    {
        var imported = await _db.GenTables.AsNoTracking().Select(t => t.TableName).ToHashSetAsync();
        var list = (await _schema.ListTablesAsync())
            .Where(t => !imported.Contains(t.Name) && !t.Name.StartsWith("gen_", StringComparison.OrdinalIgnoreCase))
            .Where(t => string.IsNullOrWhiteSpace(tableName) || t.Name.Contains(tableName, StringComparison.OrdinalIgnoreCase))
            .Where(t => string.IsNullOrWhiteSpace(tableComment) || t.Comment.Contains(tableComment, StringComparison.OrdinalIgnoreCase))
            .Select(t => new GenTable { TableName = t.Name, TableComment = t.Comment })
            .ToList();

        var rows = list.Skip((Math.Max(1, page.PageNum) - 1) * Math.Max(1, page.PageSize)).Take(Math.Max(1, page.PageSize)).ToList();
        return new TableDataInfo(rows, list.Count);
    }

    public async Task<GenTable?> SelectGenTableByIdAsync(long tableId)
    {
        var table = await _db.GenTables.AsNoTracking().FirstOrDefaultAsync(t => t.TableId == tableId);
        if (table is null) return null;
        table.Columns = await _db.GenTableColumns.AsNoTracking().Where(c => c.TableId == tableId).OrderBy(c => c.Sort).ToListAsync();
        ExpandOptions(table);
        return table;
    }

    // ------------------------------------------------------------------ 匯入 / 建表 / 同步
    public async Task ImportTablesAsync(string[] tableNames, string operatorName)
    {
        foreach (var name in tableNames.Select(n => n.Trim()).Where(n => n.Length > 0).Distinct())
        {
            if (!DbSchemaReader.IsValidIdentifier(name)) throw new ServiceException($"不合法的資料表名稱：{name}");
            if (await _db.GenTables.AnyAsync(t => t.TableName == name)) continue;

            var columns = await _schema.ListColumnsAsync(name);   // 資料表不存在時在此擲出例外
            var business = Regex.Replace(name.Split('_', StringSplitOptions.RemoveEmptyEntries).LastOrDefault() ?? name, "[^A-Za-z0-9]", "");
            if (business.Length == 0 || !char.IsLetter(business[0])) business = "t" + business;

            var table = new GenTable
            {
                TableName = name,
                TableComment = name,
                ClassName = GenCodeBuilder.Pascal(name),
                TplCategory = "crud",
                TplWebType = "element-plus",
                PackageName = "MarkKe.System",
                ModuleName = "system",
                BusinessName = business,
                FunctionName = name,
                FunctionAuthor = operatorName,
                CreateBy = operatorName,
                CreateTime = DateTime.UtcNow
            };
            _db.GenTables.Add(table);
            await _db.SaveChangesAsync();

            foreach (var col in columns) _db.GenTableColumns.Add(NewColumn(table.TableId, col, operatorName));
            await _db.SaveChangesAsync();
        }
    }

    /// <summary>以 CREATE TABLE 語句建立資料表並匯入（語法依目前使用的資料庫）。僅超級管理員可用（由控制器把關）。</summary>
    public async Task<string> CreateTableAsync(string sql, string operatorName)
    {
        if (!_schema.CanReadSchema) throw new ServiceException("目前使用的資料庫不支援以 SQL 建立資料表");
        sql = (sql ?? string.Empty).Trim();
        if (sql.EndsWith(';')) sql = sql[..^1].TrimEnd();
        if (sql.Contains(';') || sql.Contains("--") || sql.Contains("/*"))
            throw new ServiceException("只允許單一 CREATE TABLE 語句，且不可包含註解或多個語句");
        if (Regex.IsMatch(sql, @"\bas\s+select\b", RegexOptions.IgnoreCase))
            throw new ServiceException("不允許以 SELECT 建立資料表");

        var m = CreateTableRx.Match(sql);
        if (!m.Success) throw new ServiceException("SQL 必須是 CREATE TABLE 語句");
        var name = m.Groups.Cast<Group>().Skip(1).First(g => g.Success).Value;
        if (Regex.IsMatch(name, "^(sys_|gen_|sqlite_|qrtz_)", RegexOptions.IgnoreCase))
            throw new ServiceException("不可建立系統保留前綴（sys_、gen_、sqlite_、qrtz_）的資料表");
        if ((await _schema.ListTablesAsync()).Any(t => t.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
            throw new ServiceException($"資料表已存在：{name}");

#pragma warning disable EF1002 // 語句已通過上述白名單驗證，且 DDL 無法參數化
        await _db.Database.ExecuteSqlRawAsync(sql);
#pragma warning restore EF1002
        await ImportTablesAsync(new[] { name }, operatorName);
        return name;
    }

    /// <summary>重新讀取資料庫欄位：保留既有欄位的設定，新增缺少的欄位，移除已不存在的欄位。</summary>
    public async Task SynchDbAsync(string tableName)
    {
        var table = await _db.GenTables.FirstOrDefaultAsync(t => t.TableName == tableName)
            ?? throw new ServiceException("同步失敗，產生表不存在");
        var dbCols = await _schema.ListColumnsAsync(tableName);
        var existing = await _db.GenTableColumns.Where(c => c.TableId == table.TableId).ToListAsync();
        var byName = existing.ToDictionary(c => c.ColumnName ?? "", StringComparer.Ordinal);

        foreach (var col in dbCols)
        {
            if (byName.TryGetValue(col.Name, out var old))
            {
                // 保留使用者在畫面上調整過的設定，只更新由資料庫決定的結構屬性
                old.ColumnType = col.JavaType;
                old.JavaType = col.JavaType;
                old.IsPk = col.IsPk ? "1" : "0";
                old.IsIncrement = col.IsIncrement ? "1" : "0";
                old.IsRequired = col.IsRequired ? "1" : "0";
                old.Sort = col.Sort;
            }
            else
            {
                _db.GenTableColumns.Add(NewColumn(table.TableId, col, table.UpdateBy ?? "admin"));
            }
        }
        var keep = dbCols.Select(c => c.Name).ToHashSet(StringComparer.Ordinal);
        _db.GenTableColumns.RemoveRange(existing.Where(c => !keep.Contains(c.ColumnName ?? "")));
        await _db.SaveChangesAsync();
    }

    private static GenTableColumn NewColumn(long tableId, DbColumnInfo col, string by)
    {
        bool isBase = BaseColumns.Contains(col.Name, StringComparer.OrdinalIgnoreCase);
        bool isStr = col.JavaType == "String";
        string html = col.JavaType == "Date" ? "datetime"
            : Regex.IsMatch(col.Name, "remark|content|desc|memo", RegexOptions.IgnoreCase) ? "textarea" : "input";
        return new GenTableColumn
        {
            TableId = tableId,
            ColumnName = col.Name,
            ColumnComment = col.Comment,
            ColumnType = col.JavaType,
            JavaType = col.JavaType,
            JavaField = JsonNamingPolicy.CamelCase.ConvertName(GenCodeBuilder.Pascal(col.Name)),
            IsPk = col.IsPk ? "1" : "0",
            IsIncrement = col.IsIncrement ? "1" : "0",
            IsRequired = col.IsRequired ? "1" : "0",
            IsInsert = (col.IsIncrement || isBase) ? "0" : "1",
            IsEdit = (col.IsPk || isBase) ? "0" : "1",
            IsList = (col.IsPk || col.Name is "create_by" or "update_by" or "update_time") ? "0" : "1",
            IsQuery = (isStr && !col.IsPk && !isBase) ? "1" : "0",
            QueryType = isStr ? "LIKE" : "EQ",
            HtmlType = html,
            Sort = col.Sort,
            CreateBy = by,
            CreateTime = DateTime.UtcNow
        };
    }

    // ------------------------------------------------------------------ 更新 / 刪除
    public async Task UpdateGenTableAsync(GenTable dto, string operatorName)
    {
        var table = await _db.GenTables.FirstOrDefaultAsync(t => t.TableId == dto.TableId)
            ?? throw new ServiceException("產生表不存在");
        var columns = await _db.GenTableColumns.Where(c => c.TableId == table.TableId).ToListAsync();
        var dtoCols = dto.Columns.Where(c => columns.Any(x => x.ColumnId == c.ColumnId)).ToDictionary(c => c.ColumnId);

        // 先以「候選物件」驗證，通過後才修改被追蹤的實體。
        // 否則驗證失敗時，髒資料仍留在 DbContext 中，會被同一請求內 [Log] 篩選器的 SaveChanges 一併寫入資料庫。
        var candidate = new GenTable
        {
            TableName = table.TableName,
            ClassName = dto.ClassName, PackageName = dto.PackageName, ModuleName = dto.ModuleName, BusinessName = dto.BusinessName,
            Columns = columns.Select(col => new GenTableColumn
            {
                ColumnName = col.ColumnName,
                JavaField = dtoCols.TryGetValue(col.ColumnId, out var d) ? d.JavaField : col.JavaField,
                DictType = dtoCols.TryGetValue(col.ColumnId, out var d2) ? d2.DictType ?? string.Empty : col.DictType
            }).ToList()
        };
        GenCodeBuilder.ValidateNames(candidate);

        table.TableComment = dto.TableComment ?? table.TableComment;
        table.ClassName = dto.ClassName;
        table.FunctionAuthor = dto.FunctionAuthor;
        table.Remark = dto.Remark;
        table.TplCategory = string.IsNullOrWhiteSpace(dto.TplCategory) ? "crud" : dto.TplCategory;
        table.TplWebType = string.IsNullOrWhiteSpace(dto.TplWebType) ? "element-plus" : dto.TplWebType;
        table.PackageName = dto.PackageName;
        table.ModuleName = dto.ModuleName;
        table.BusinessName = dto.BusinessName;
        table.FunctionName = dto.FunctionName;
        table.FormColNum = dto.FormColNum is >= 1 and <= 3 ? dto.FormColNum : 1;
        table.GenType = dto.GenType == "1" ? "1" : "0";
        table.GenPath = string.IsNullOrWhiteSpace(dto.GenPath) ? "/" : dto.GenPath;
        table.SubTableName = dto.SubTableName;
        table.SubTableFkName = dto.SubTableFkName;
        table.Options = BuildOptions(dto);
        table.UpdateBy = operatorName;
        table.UpdateTime = DateTime.UtcNow;

        foreach (var col in columns)
        {
            if (!dtoCols.TryGetValue(col.ColumnId, out var d)) continue;
            col.ColumnComment = d.ColumnComment;
            col.JavaType = d.JavaType;
            col.JavaField = d.JavaField;
            col.IsInsert = d.IsInsert;
            col.IsEdit = d.IsEdit;
            col.IsList = d.IsList;
            col.IsQuery = d.IsQuery;
            col.IsRequired = d.IsRequired;
            col.QueryType = string.IsNullOrWhiteSpace(d.QueryType) ? "EQ" : d.QueryType;
            col.HtmlType = d.HtmlType;
            col.DictType = d.DictType ?? string.Empty;
            col.Sort = d.Sort;
            col.UpdateBy = operatorName;
            col.UpdateTime = DateTime.UtcNow;
        }
        await _db.SaveChangesAsync();
    }

    public async Task<int> DeleteGenTableByIdsAsync(long[] tableIds)
    {
        var cols = await _db.GenTableColumns.Where(c => tableIds.Contains(c.TableId)).ToListAsync();
        _db.GenTableColumns.RemoveRange(cols);
        var tables = await _db.GenTables.Where(t => tableIds.Contains(t.TableId)).ToListAsync();
        _db.GenTables.RemoveRange(tables);
        return await _db.SaveChangesAsync();
    }

    // ------------------------------------------------------------------ 產生
    public async Task<List<GeneratedFile>> GenerateAsync(long tableId)
    {
        var table = await SelectGenTableByIdAsync(tableId) ?? throw new ServiceException("產生表不存在");
        GenTable? sub = null;
        if (table.TplCategory == "sub" && !string.IsNullOrWhiteSpace(table.SubTableName))
        {
            var subId = await _db.GenTables.AsNoTracking().Where(t => t.TableName == table.SubTableName).Select(t => (long?)t.TableId).FirstOrDefaultAsync();
            sub = subId is null ? null : await SelectGenTableByIdAsync(subId.Value);
            if (sub is null) throw new ServiceException($"子表「{table.SubTableName}」尚未匯入產生器，請先匯入");
        }
        return GenCodeBuilder.Build(table, sub);
    }

    /// <summary>預覽：鍵為 vm/…（前端分頁標籤取自其檔名），值為程式碼。</summary>
    public async Task<Dictionary<string, string>> PreviewCodeAsync(long tableId)
        => (await GenerateAsync(tableId)).ToDictionary(f => f.PreviewKey, f => f.Content);

    public async Task<byte[]> DownloadCodeZipAsync(string[] tableNames)
    {
        var tables = await _db.GenTables.AsNoTracking().Where(t => tableNames.Contains(t.TableName)).ToListAsync();
        if (tables.Count == 0) throw new ServiceException("沒有可產生的資料表");

        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, true))
        {
            foreach (var t in tables)
                foreach (var f in await GenerateAsync(t.TableId))
                {
                    var entry = zip.CreateEntry(f.RelativePath);
                    await using var writer = new StreamWriter(entry.Open(), new UTF8Encoding(false));
                    await writer.WriteAsync(f.Content);
                }
        }
        return ms.ToArray();
    }

    /// <summary>寫入伺服器磁碟。目標目錄必須落在 Generator:OutputRoot 之下（預設 ./generated），防止任意路徑寫檔。</summary>
    public async Task<string> GenerateToDiskAsync(string tableName)
    {
        var table = await _db.GenTables.AsNoTracking().FirstOrDefaultAsync(t => t.TableName == tableName)
            ?? throw new ServiceException("產生表不存在");
        var files = await GenerateAsync(table.TableId);

        var root = Path.GetFullPath(_config["Generator:OutputRoot"] is { Length: > 0 } r ? r : Path.Combine(Directory.GetCurrentDirectory(), "generated"));
        var rel = (table.GenPath ?? "/").Replace('\\', '/').Trim('/');
        var target = Path.GetFullPath(Path.Combine(root, rel));
        if (!IsUnder(target, root)) throw new ServiceException($"自訂路徑必須位於輸出根目錄之下：{root}");

        foreach (var f in files)
        {
            var full = Path.GetFullPath(Path.Combine(target, f.RelativePath));
            if (!IsUnder(full, target)) throw new ServiceException("產生的檔案路徑不合法");
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            await File.WriteAllTextAsync(full, f.Content, new UTF8Encoding(false));
        }
        return target;
    }

    private static bool IsUnder(string path, string root)
    {
        var r = root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        return path.Equals(r, StringComparison.OrdinalIgnoreCase)
            || path.StartsWith(r + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }

    // ------------------------------------------------------------------ options（JSON）
    private static string? BuildOptions(GenTable dto)
    {
        var map = new Dictionary<string, string>();
        var fromTop = new Dictionary<string, string?>
        {
            ["treeCode"] = dto.TreeCode, ["treeName"] = dto.TreeName,
            ["treeParentCode"] = dto.TreeParentCode, ["parentMenuId"] = dto.ParentMenuId
        };
        foreach (var k in OptionKeys)
        {
            string? v = fromTop[k];
            if (string.IsNullOrEmpty(v) && dto.Params.TryGetValue(k, out var pv) && pv is not null)
                v = pv is JsonElement je ? (je.ValueKind == JsonValueKind.String ? je.GetString() : je.ToString()) : pv.ToString();
            if (!string.IsNullOrEmpty(v)) map[k] = v;
        }
        return map.Count == 0 ? null : JsonSerializer.Serialize(map);
    }

    private static void ExpandOptions(GenTable t)
    {
        if (string.IsNullOrWhiteSpace(t.Options)) return;
        try
        {
            using var doc = JsonDocument.Parse(t.Options);
            string? Get(string k) => doc.RootElement.TryGetProperty(k, out var v) ? (v.ValueKind == JsonValueKind.String ? v.GetString() : v.ToString()) : null;
            t.TreeCode = Get("treeCode");
            t.TreeName = Get("treeName");
            t.TreeParentCode = Get("treeParentCode");
            t.ParentMenuId = Get("parentMenuId");
        }
        catch (JsonException) { /* options 格式損壞時忽略 */ }
    }
}

public static class GeneratorServiceExtensions
{
    public static IServiceCollection AddMarkKeGenerator(this IServiceCollection services)
    {
        services.AddScoped<DbSchemaReader>();
        services.AddScoped<GenTableService>();
        return services;
    }
}
