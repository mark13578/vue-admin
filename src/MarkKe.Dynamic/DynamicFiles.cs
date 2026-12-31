using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MarkKe.Common.Exceptions;
using MarkKe.Framework.Security;
using MarkKe.Storage;
using MarkKe.Workflow;

namespace MarkKe.Dynamic;

/// <summary>附件欄位：檔案放在共用檔案儲存（<see cref="StorageService"/>），欄位只存檔案編號（逗號分隔）。</summary>
public partial class DynamicService
{
    private StorageService Files => _sp.GetRequiredService<StorageService>();
    public static string FileScope(string code) => "dyn:" + code;
    public const string FilesSuffix = "__files";
    private static List<long> ParseIds(object? v) => v is null ? [] : Convert.ToString(v)!.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(long.Parse).ToList();

    private sealed record FileOps(List<(string Field, List<long> Ids)> Bind, List<long> Delete);

    /// <summary>檢查要存的附件欄位：檔案存在、屬於這張表單、沒被別的資料使用、副檔名與大小符合；並算出儲存後要綁定與要刪除的檔案。</summary>
    private async Task<FileOps> PrepareFilesAsync(FormDef def, IDictionary<string, object?> values, IReadOnlyDictionary<string, object?>? old, long? rowId, CancellationToken ct)
    {
        var ops = new FileOps([], []);
        foreach (var f in def.Fields.Where(f => f.Type == FieldTypes.File))
        {
            if (!values.TryGetValue(f.Name, out var nv)) continue;
            var ids = ParseIds(nv); var before = ParseIds(old is null ? null : old.GetValueOrDefault(f.Name));
            var objs = ids.Count == 0 ? [] : await Files.FindAsync(ids, ct);
            foreach (var id in ids)
            {
                var o = objs.FirstOrDefault(x => x.FileId == id) ?? throw new ServiceException($"「{f.Label}」的檔案不存在或已被移除，請重新上傳");
                if (o.Scope != FileScope(def.Code)) throw new ServiceException($"「{f.Label}」的檔案不屬於這張表單");
                if (o.RefId is not null && (o.RefId != rowId || o.RefField != f.Name)) throw new ServiceException($"「{f.Label}」的檔案已被其他資料使用");
                if (!string.IsNullOrWhiteSpace(f.Accept))
                {
                    var ok = f.Accept.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Any(a => o.FileName.EndsWith(a, StringComparison.OrdinalIgnoreCase));
                    if (!ok) throw new ServiceException($"「{f.Label}」只接受 {f.Accept} 檔案（{o.FileName}）");
                }
                if (f.MaxFileMb > 0 && o.Size > f.MaxFileMb * 1024L * 1024) throw new ServiceException($"「{f.Label}」單一檔案不能超過 {f.MaxFileMb} MB（{o.FileName}）");
            }
            ops.Bind.Add((f.Name, ids.Where(i => !before.Contains(i)).ToList()));
            ops.Delete.AddRange(before.Where(i => !ids.Contains(i)));
        }
        return ops;
    }

    private async Task ApplyFilesAsync(FormDef def, FileOps ops, long rowId, CancellationToken ct)
    {
        foreach (var (field, ids) in ops.Bind) await Files.BindAsync(ids, FileScope(def.Code), rowId, field, ct);
        await Files.DeleteAsync(ops.Delete, ct);
    }

    /// <summary>每列加上 <c>欄位名__files</c>：[{id, name, size}]，頁面顯示與下載用。</summary>
    private async Task AttachFilesAsync(FormDef def, IList<Dictionary<string, object?>> rows, CancellationToken ct)
    {
        var fields = def.Fields.Where(f => f.Type == FieldTypes.File).ToList();
        if (fields.Count == 0 || rows.Count == 0) return;
        var all = rows.SelectMany(r => fields.SelectMany(f => ParseIds(r.GetValueOrDefault(f.Name)))).Distinct().ToList();
        if (all.Count == 0) return;
        var map = (await Files.FindAsync(all, ct)).ToDictionary(x => x.FileId);
        foreach (var r in rows)
            foreach (var f in fields)
            {
                var ids = ParseIds(r.GetValueOrDefault(f.Name));
                if (ids.Count > 0) r[f.Name + FilesSuffix] = ids.Where(map.ContainsKey).Select(i => new { id = i, name = map[i].FileName, size = map[i].Size }).ToList();
            }
    }

    private async Task DeleteRowFilesAsync(FormDef def, IEnumerable<Dictionary<string, object?>> rows, CancellationToken ct)
    {
        var ids = rows.SelectMany(r => def.Fields.Where(f => f.Type == FieldTypes.File).SelectMany(f => ParseIds(r.GetValueOrDefault(f.Name)))).ToList();
        await Files.DeleteAsync(ids, ct);
    }
}

/// <summary>自訂表單附件的權限：上傳需要新增／修改權限（或是這張表單簽核單的待辦人）；下載需要查詢權限，或是該單據的起單人／簽核人。</summary>
public sealed class DynamicFilePolicy : IFileAccessPolicy
{
    private readonly WorkflowDbContext _wf;
    public DynamicFilePolicy(WorkflowDbContext wf) => _wf = wf;
    public string ScopePrefix => "dyn:";

    private static bool Has(LoginUser u, string perm) => u.Permissions.Contains("*:*:*") || u.Permissions.Contains(perm);

    public async Task<bool> CanUploadAsync(string scope, LoginUser user, CancellationToken ct)
    {
        var code = scope["dyn:".Length..];
        if (Has(user, $"dyn:{code}:add") || Has(user, $"dyn:{code}:edit")) return true;
        var prefix = $"dyn:{code}:";
        return await (from t in _wf.Tasks.AsNoTracking() join i in _wf.Instances.AsNoTracking() on t.InstanceId equals i.InstanceId
                      where t.AssigneeId == user.UserId && t.Status == "pending" && i.BusinessKey != null && i.BusinessKey.StartsWith(prefix) select t.TaskId).AnyAsync(ct);
    }

    public async Task<bool> CanReadAsync(FileObject file, LoginUser user, CancellationToken ct)
    {
        var code = file.Scope["dyn:".Length..];
        if (Has(user, $"dyn:{code}:list")) return true;
        var key = $"dyn:{code}:{file.RefId}";
        return await _wf.Instances.AsNoTracking().AnyAsync(i => i.BusinessKey == key && (i.InitiatorId == user.UserId || _wf.Tasks.Any(t => t.InstanceId == i.InstanceId && t.AssigneeId == user.UserId)), ct);
    }
}
