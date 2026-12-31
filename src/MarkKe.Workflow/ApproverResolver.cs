using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using MarkKe.Common.Constants;
using MarkKe.Data;

namespace MarkKe.Workflow;

public sealed class ResolveResult
{
    /// <summary>最後要簽核的人（已去重）。</summary>
    public List<long> Users { get; } = new();
    /// <summary>設定的來源完全找不到人（例如角色沒有成員、部門沒設主管）→ 流程暫停等管理員處理。</summary>
    public bool NoneExist { get; set; }
    /// <summary>找得到人，但全都是起單人自己，依「起單人規則」被排除 → 自動略過這一關。</summary>
    public bool OnlyInitiator => !NoneExist && Users.Count == 0;
    public string? Problem { get; set; }
}

/// <summary>依簽核節點的設定，用組織資料（部門、主管、角色、職務）找出實際的簽核人。</summary>
public class ApproverResolver
{
    private readonly MarkKeDbContext _db;
    public ApproverResolver(MarkKeDbContext db) => _db = db;

    public async Task<ResolveResult> ResolveAsync(WfNode node, WfInstance inst, CancellationToken ct = default)
    {
        var res = new ResolveResult();
        var found = new List<long>();
        var problems = new List<string>();
        var data = FormData.Parse(inst.DataJson);

        foreach (var spec in node.Approvers)
        {
            var before = found.Count;
            switch (spec.Type)
            {
                case ApproverTypes.User:
                    found.AddRange(await Active(spec.UserId is { } u ? [u] : [], ct));
                    break;
                case ApproverTypes.Role:
                    found.AddRange(await Active(await _db.SysUserRoles.AsNoTracking().Where(x => x.RoleId == spec.RoleId).Select(x => x.UserId).ToListAsync(ct), ct));
                    break;
                case ApproverTypes.Post:
                    found.AddRange(await Active(await _db.SysUserPosts.AsNoTracking().Where(x => x.PostId == spec.PostId).Select(x => x.UserId).ToListAsync(ct), ct));
                    break;
                case ApproverTypes.DeptPost:
                {
                    var inPost = await _db.SysUserPosts.AsNoTracking().Where(x => x.PostId == spec.PostId).Select(x => x.UserId).ToListAsync(ct);
                    var inDept = await _db.SysUsers.AsNoTracking().Where(u => u.DeptId == spec.DeptId && inPost.Contains(u.UserId)).Select(u => u.UserId).ToListAsync(ct);
                    found.AddRange(await Active(inDept, ct));
                    break;
                }
                case ApproverTypes.Initiator:
                    found.Add(inst.InitiatorId);
                    break;
                case ApproverTypes.Field:
                    found.AddRange(await Active(data.UserIds(spec.Field ?? ""), ct));
                    break;
                case ApproverTypes.DeptLeader:
                {
                    var leader = await FindLeaderAsync(inst, spec.Level, node.SelfRule == "up", ct);
                    if (leader is { } l) found.Add(l);
                    break;
                }
            }
            if (found.Count == before) problems.Add(Describe(spec));
        }

        var distinct = found.Distinct().ToList();
        if (distinct.Count == 0) { res.NoneExist = true; res.Problem = "找不到簽核人：" + string.Join("、", problems); return res; }
        res.Users.AddRange(node.SelfRule == "allow" ? distinct : distinct.Where(x => x != inst.InitiatorId));
        return res;
    }

    /// <summary>起單人所屬部門往上的主管。level 1 = 所屬部門；該層沒設主管就往上找第一個有主管的；skipSelf 時主管是起單人本人就繼續往上。</summary>
    private async Task<long?> FindLeaderAsync(WfInstance inst, int level, bool skipSelf, CancellationToken ct)
    {
        if (inst.InitiatorDeptId is not { } deptId) return null;
        var dept = await _db.SysDepts.AsNoTracking().FirstOrDefaultAsync(d => d.DeptId == deptId, ct);
        if (dept is null) return null;
        // 由下往上的部門鏈：自己、上一層…直到最上層
        var upIds = dept.Ancestors.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(long.Parse).Where(i => i != 0).Reverse().ToList();
        var chainIds = new List<long> { dept.DeptId }; chainIds.AddRange(upIds);
        var depts = await _db.SysDepts.AsNoTracking().Where(d => chainIds.Contains(d.DeptId)).ToDictionaryAsync(d => d.DeptId, ct);
        for (var i = Math.Max(level, 1) - 1; i < chainIds.Count; i++)
        {
            if (!depts.TryGetValue(chainIds[i], out var d) || d.LeaderUserId is not { } leader) continue;
            if (skipSelf && leader == inst.InitiatorId) continue;
            if ((await Active([leader], ct)).Count == 0) continue;
            return leader;
        }
        return null;
    }

    private async Task<List<long>> Active(IEnumerable<long> ids, CancellationToken ct)
    {
        var list = ids.Distinct().ToList();
        if (list.Count == 0) return [];
        return await _db.SysUsers.AsNoTracking().Where(u => list.Contains(u.UserId) && u.Status == MarkKeConstants.Normal && u.DelFlag == MarkKeConstants.DelFlagExist).Select(u => u.UserId).ToListAsync(ct);
    }

    private static string Describe(ApproverSpec s) => s.Type switch
    {
        ApproverTypes.User => $"使用者 {s.UserId} 不存在或已停用",
        ApproverTypes.Role => $"角色 {s.RoleId} 沒有可用的成員",
        ApproverTypes.Post => $"職務 {s.PostId} 沒有可用的成員",
        ApproverTypes.DeptPost => $"部門 {s.DeptId} 沒有擔任職務 {s.PostId} 的人",
        ApproverTypes.DeptLeader => $"起單人所屬部門往上第 {s.Level} 級沒有可用的部門主管",
        ApproverTypes.Field => $"表單欄位 {s.Field} 沒有有效的使用者編號",
        _ => s.Type
    };
}

/// <summary>表單資料（JSON 物件）的讀取與條件比對。</summary>
public sealed class FormData
{
    private readonly Dictionary<string, JsonElement> _values = new(StringComparer.OrdinalIgnoreCase);

    public static FormData Parse(string? json, long? initiatorId = null, long? deptId = null)
    {
        var f = new FormData();
        if (!string.IsNullOrWhiteSpace(json))
            try
            {
                using var doc = JsonDocument.Parse(json);
                if (doc.RootElement.ValueKind == JsonValueKind.Object)
                    foreach (var p in doc.RootElement.EnumerateObject()) f._values[p.Name] = p.Value.Clone();
            }
            catch (JsonException) { }
        return f;
    }

    public bool TryGet(string name, out JsonElement value) => _values.TryGetValue(name, out value);

    public IEnumerable<long> UserIds(string field)
    {
        if (!_values.TryGetValue(field, out var v)) yield break;
        if (v.ValueKind == JsonValueKind.Array) { foreach (var item in v.EnumerateArray()) if (ToLong(item) is { } id) yield return id; }
        else if (ToLong(v) is { } one) yield return one;
    }

    private static long? ToLong(JsonElement e) => e.ValueKind switch
    {
        JsonValueKind.Number when e.TryGetInt64(out var n) => n,
        JsonValueKind.String when long.TryParse(e.GetString(), out var n) => n,
        _ => null
    };

    private static string? Text(JsonElement e) => e.ValueKind switch
    {
        JsonValueKind.String => e.GetString(),
        JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False => e.GetRawText(),
        _ => null
    };

    /// <summary>所有條件都成立才回傳 true。欄位不存在視為不成立。</summary>
    public bool Matches(IEnumerable<WfCondition> conditions) => conditions.All(Matches);

    public bool Matches(WfCondition c)
    {
        if (!_values.TryGetValue(c.Field, out var v)) return false;
        var actual = Text(v);
        if (actual is null) return false;
        var expected = c.Value ?? "";
        switch (c.Op)
        {
            case "in": return expected.Split(',').Select(s => s.Trim()).Any(s => string.Equals(s, actual, StringComparison.OrdinalIgnoreCase));
            case "contains": return actual.Contains(expected, StringComparison.OrdinalIgnoreCase);
        }
        if (decimal.TryParse(actual, out var a) && decimal.TryParse(expected, out var e))
            return c.Op switch { "eq" => a == e, "ne" => a != e, "gt" => a > e, "ge" => a >= e, "lt" => a < e, "le" => a <= e, _ => false };
        var cmp = string.Compare(actual, expected, StringComparison.OrdinalIgnoreCase);
        return c.Op switch { "eq" => cmp == 0, "ne" => cmp != 0, "gt" => cmp > 0, "ge" => cmp >= 0, "lt" => cmp < 0, "le" => cmp <= 0, _ => false };
    }
}
