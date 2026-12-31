using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MarkKe.Data;
using MarkKe.Data.Entities;
using MarkKe.Notify;
using MarkKe.Workflow;

namespace MarkKe.Tests;

/// <summary>簽核引擎：流程圖驗證、簽核人解析、會簽／或簽／並簽、退回、轉交、加簽、暫停恢復、逾時、通知事件。</summary>
public class WorkflowTests : IClassFixture<ApiFactory>, IDisposable
{
    private readonly ApiFactory _f;
    private readonly List<IDisposable> _hosts = new();
    public WorkflowTests(ApiFactory f) => _f = f;
    public void Dispose() { foreach (var h in _hosts) h.Dispose(); }

    // ---------------------------------------------------------------- 測試用的通知記錄與完成回呼
    private sealed class RecNotifier : INotifier
    {
        public List<(string Code, Dictionary<string, string> P)> Events { get; } = new();
        public List<NotifyRequest> Direct { get; } = new();
        public Task<NotifyResult> SendAsync(NotifyRequest request, CancellationToken ct = default) { Direct.Add(request); return Task.FromResult(new NotifyResult()); }
        public Task<NotifyResult> SendTemplateAsync(string templateCode, IEnumerable<NotifyRecipient> recipients, IReadOnlyDictionary<string, string>? parameters = null, IEnumerable<string>? channels = null, CancellationToken ct = default) => Task.FromResult(new NotifyResult());
        public Task<NotifyResult> PublishAsync(string eventCode, IReadOnlyDictionary<string, string>? parameters = null, IEnumerable<NotifyRecipient>? callerRecipients = null, CancellationToken ct = default)
        { Events.Add((eventCode, new(parameters ?? new Dictionary<string, string>()))); return Task.FromResult(new NotifyResult()); }
        public IEnumerable<Dictionary<string, string>> Of(string code) => Events.Where(e => e.Code == code).Select(e => e.P);
    }

    private sealed class RecListener : IWorkflowListener
    {
        public List<(long Id, string Result)> Done { get; } = new();
        public Task OnFinishedAsync(WfInstance instance, string result, CancellationToken ct) { Done.Add((instance.InstanceId, result)); return Task.CompletedTask; }
    }

    private sealed class Ctx
    {
        public WebApplicationFactory<Program> App = null!;
        public RecNotifier Notes = new();
        public RecListener Listener = new();
    }

    private Ctx NewCtx(bool fakeNotifier = true)
    {
        var c = new Ctx();
        c.App = _f.WithWebHostBuilder(b => b.ConfigureServices(s =>
        {
            if (fakeNotifier) s.AddScoped<INotifier>(_ => c.Notes);
            s.AddSingleton<IWorkflowListener>(c.Listener);
        }));
        _hosts.Add(c.App);
        return c;
    }

    private static async Task<T> InScope<T>(Ctx c, Func<IServiceProvider, Task<T>> work)
    {
        using var scope = c.App.Services.CreateScope();
        return await work(scope.ServiceProvider);
    }

    private static Task InScope(Ctx c, Func<IServiceProvider, Task> work) => InScope<int>(c, async sp => { await work(sp); return 0; });

    // ---------------------------------------------------------------- 組織資料與流程圖的小工具
    private static int _seq;

    private static async Task<long> NewUser(Ctx c, string name, long deptId)
    {
        var uname = $"{name}{Interlocked.Increment(ref _seq)}";
        return await InScope(c, async sp =>
        {
            var db = sp.GetRequiredService<MarkKeDbContext>();
            var u = new SysUser { UserName = uname, NickName = name, DeptId = deptId, Status = "0", DelFlag = "0", Password = "x", UserType = "00" };
            db.SysUsers.Add(u);
            await db.SaveChangesAsync();
            return u.UserId;
        });
    }

    private static async Task<long> NewDept(Ctx c, string name, long parentId, long? leader = null)
    {
        return await InScope(c, async sp =>
        {
            var db = sp.GetRequiredService<MarkKeDbContext>();
            var parent = await db.SysDepts.FirstAsync(d => d.DeptId == parentId);
            var d = new SysDept { ParentId = parentId, Ancestors = parent.Ancestors + "," + parentId, DeptName = name + Interlocked.Increment(ref _seq), Status = "0", DelFlag = "0", LeaderUserId = leader };
            db.SysDepts.Add(d);
            await db.SaveChangesAsync();
            return d.DeptId;
        });
    }

    private static Task SetLeader(Ctx c, long deptId, long? leader) => InScope(c, async sp =>
    {
        var db = sp.GetRequiredService<MarkKeDbContext>();
        (await db.SysDepts.FirstAsync(d => d.DeptId == deptId)).LeaderUserId = leader;
        await db.SaveChangesAsync();
    });

    private static ApproverSpec U(long id) => new() { Type = ApproverTypes.User, UserId = id };
    private static ApproverSpec Leader(int level) => new() { Type = ApproverTypes.DeptLeader, Level = level };
    private static WfNode Start() => new() { Id = "s", Type = WfNodeTypes.Start, Name = "開始" };
    private static WfNode End() => new() { Id = "e", Type = WfNodeTypes.End, Name = "結束" };
    private static WfNode Ap(string id, string mode, params ApproverSpec[] who) => new() { Id = id, Type = WfNodeTypes.Approval, Name = id, Mode = mode, Approvers = who.ToList() };
    private static WfEdge E(string a, string b, bool def = false, params WfCondition[] cond) => new() { From = a, To = b, IsDefault = def, Conditions = cond.ToList() };
    private static WfGraph Chain(params WfNode[] mid)
    {
        var g = new WfGraph();
        g.Nodes.Add(Start()); g.Nodes.AddRange(mid); g.Nodes.Add(End());
        var ids = new[] { "s" }.Concat(mid.Select(n => n.Id)).Append("e").ToList();
        for (var i = 0; i < ids.Count - 1; i++) g.Edges.Add(E(ids[i], ids[i + 1]));
        return g;
    }

    private static async Task<string> Publish(Ctx c, WfGraph g, string? code = null)
    {
        code ??= "t" + Interlocked.Increment(ref _seq);
        Assert.Empty(g.Validate());
        await InScope(c, async sp =>
        {
            var db = sp.GetRequiredService<WorkflowDbContext>();
            db.Definitions.Add(new WfDefinition { Code = code, Name = "測試流程" + code, Version = 1, Status = "1", GraphJson = g.ToJson(), PublishTime = DateTime.UtcNow });
            await db.SaveChangesAsync();
        });
        return code;
    }

    private static Task<WfInstance> Start(Ctx c, string code, long initiator, Dictionary<string, object?>? data = null, string title = "測試單")
        => InScope(c, sp => sp.GetRequiredService<IWorkflowService>().StartAsync(new StartRequest { DefinitionCode = code, InitiatorId = initiator, Title = title, Data = data }));

    private static Task Act(Ctx c, long taskId, long user, string action, string? comment = null, long? to = null, List<long>? users = null, Dictionary<string, object?>? data = null)
        => InScope(c, sp => sp.GetRequiredService<IWorkflowService>().ActAsync(taskId, user, new TaskActionRequest { Action = action, Comment = comment, ToUserId = to, UserIds = users, Data = data }));

    private static Task<List<WfTask>> Pending(Ctx c, long instanceId) => InScope(c, sp => sp.GetRequiredService<WorkflowDbContext>().Tasks.AsNoTracking().Where(t => t.InstanceId == instanceId && t.Status == "pending").OrderBy(t => t.TaskId).ToListAsync());
    private static Task<WfInstance> Inst(Ctx c, long id) => InScope(c, sp => sp.GetRequiredService<WorkflowDbContext>().Instances.AsNoTracking().FirstAsync(i => i.InstanceId == id));
    private static async Task<WfTask> TaskOf(Ctx c, long instanceId, long user) => (await Pending(c, instanceId)).Single(t => t.AssigneeId == user);
    private static async Task Approve(Ctx c, long instanceId, long user, string? comment = null) => await Act(c, (await TaskOf(c, instanceId, user)).TaskId, user, WfActions.Approve, comment);

    // ================================================================ 流程圖驗證
    [Fact]
    public void Graph_validation_rejects_broken_flows_and_accepts_a_good_one()
    {
        Assert.Empty(Chain(Ap("a", "all", U(1))).Validate());
        Assert.Contains(Chain(Ap("a", "all")).Validate(), e => e.Contains("沒有設定簽核人"));
        Assert.Contains(Chain(Ap("a", "x", U(1))).Validate(), e => e.Contains("簽核方式"));
        Assert.Empty(Chain(Ap("a", "ratio", U(1))).Validate());                                  // ratio 預設 50，合法

        var noStart = Chain(Ap("a", "all", U(1))); noStart.Nodes.RemoveAll(n => n.Type == WfNodeTypes.Start); noStart.Edges.RemoveAll(e => e.From == "s");
        Assert.Contains(noStart.Validate(), e => e.Contains("開始節點"));

        var loop = Chain(Ap("a", "all", U(1)), Ap("b", "all", U(1)));
        loop.Edges.Add(E("b", "a"));                                                    // b 有兩條出線 + 迴圈
        Assert.NotEmpty(loop.Validate());

        var cycle = new WfGraph { Nodes = { Start(), Ap("a", "all", U(1)), Ap("b", "all", U(1)), End() }, Edges = { E("s", "a"), E("a", "b"), E("b", "a") } };
        Assert.NotEmpty(cycle.Validate());

        var island = Chain(Ap("a", "all", U(1))); island.Nodes.Add(Ap("x", "all", U(1))); island.Edges.Add(E("x", "e"));
        Assert.Contains(island.Validate(), e => e.Contains("沒有進線") || e.Contains("走不到"));

        var join1 = new WfGraph { Nodes = { Start(), new WfNode { Id = "j", Type = WfNodeTypes.ParallelJoin }, End() }, Edges = { E("s", "j"), E("j", "e") } };
        Assert.Contains(join1.Validate(), e => e.Contains("至少要有兩條進線"));

        var exNoCond = new WfGraph { Nodes = { Start(), new WfNode { Id = "x", Type = WfNodeTypes.Exclusive }, Ap("a", "all", U(1)), Ap("b", "all", U(1)), End() },
            Edges = { E("s", "x"), E("x", "a"), E("x", "b"), E("a", "e"), E("b", "e") } };
        Assert.Contains(exNoCond.Validate(), e => e.Contains("沒有設定條件"));

        var dangling = Chain(Ap("a", "all", U(1))); dangling.Edges.Add(E("a", "ghost"));
        Assert.Contains(dangling.Validate(), e => e.Contains("不存在的節點"));
    }

    // ================================================================ 你的範例：工程師 → 主管 → 一級主管 → 總經理 → 回簽給起單人
    [Fact]
    public async Task Example_flow_engineer_manager_level1_gm_and_back_to_the_initiator()
    {
        var c = NewCtx();
        var gm = await NewUser(c, "總經理", 100);
        var l1 = await NewUser(c, "一級主管", 101);
        var mgr = await NewUser(c, "主管", 103);
        var eng = await NewUser(c, "工程師", 103);
        await SetLeader(c, 103, mgr); await SetLeader(c, 101, l1); await SetLeader(c, 100, gm);

        var back = Ap("back", "all", new ApproverSpec { Type = ApproverTypes.Initiator }); back.SelfRule = "allow";   // 回簽給起單人
        var code = await Publish(c, Chain(Ap("mgr", "all", Leader(1)), Ap("l1", "all", Leader(2)), Ap("gm", "all", Leader(3)), back));
        var inst = await Start(c, code, eng, title: "採購申請");

        Assert.Equal(WfInstanceStatus.Running, inst.Status);
        var t1 = Assert.Single(await Pending(c, inst.InstanceId));
        Assert.Equal(mgr, t1.AssigneeId);
        await Assert.ThrowsAsync<MarkKe.Common.Exceptions.ServiceException>(() => Act(c, t1.TaskId, eng, WfActions.Approve));          // 不是自己的待辦
        await Act(c, t1.TaskId, mgr, WfActions.Approve, "可");
        await Assert.ThrowsAsync<MarkKe.Common.Exceptions.ServiceException>(() => Act(c, t1.TaskId, mgr, WfActions.Approve));          // 不能重複處理

        Assert.Equal(l1, Assert.Single(await Pending(c, inst.InstanceId)).AssigneeId);
        await Approve(c, inst.InstanceId, l1);
        Assert.Equal(gm, Assert.Single(await Pending(c, inst.InstanceId)).AssigneeId);
        await Approve(c, inst.InstanceId, gm);
        Assert.Equal(eng, Assert.Single(await Pending(c, inst.InstanceId)).AssigneeId);                                                 // 回簽給起單人
        Assert.Equal(WfInstanceStatus.Running, (await Inst(c, inst.InstanceId)).Status);
        await Approve(c, inst.InstanceId, eng);

        var done = await Inst(c, inst.InstanceId);
        Assert.Equal(WfInstanceStatus.Approved, done.Status);
        Assert.NotNull(done.EndTime);
        Assert.Contains(c.Listener.Done, d => d.Id == inst.InstanceId && d.Result == "approved");
        var logs = await InScope(c, sp => sp.GetRequiredService<WorkflowDbContext>().Logs.AsNoTracking().Where(l => l.InstanceId == inst.InstanceId).OrderBy(l => l.LogId).Select(l => l.Action).ToListAsync());
        Assert.Equal(["start", "approve", "approve", "approve", "approve", "approved"], logs);

        // 通知事件：起單、每個待辦各一次（帶被指派人）、結案
        Assert.Single(c.Notes.Of("wf.started"));
        Assert.Equal([mgr, l1, gm, eng], c.Notes.Of("wf.task").Select(p => long.Parse(p["assigneeId"])).ToArray());
        Assert.Equal("approved", Assert.Single(c.Notes.Of("wf.finished"))["result"]);
        Assert.Equal(eng.ToString(), c.Notes.Of("wf.finished").Single()["initiatorId"]);
    }

    // ================================================================ 簽核人來源
    [Fact]
    public async Task Approvers_can_come_from_role_post_dept_post_form_field_and_are_deduplicated()
    {
        var c = NewCtx();
        var a = await NewUser(c, "甲", 103); var b = await NewUser(c, "乙", 103); var d = await NewUser(c, "丁", 104); var boss = await NewUser(c, "表單指定", 103);
        var role = await InScope(c, async sp => { var db = sp.GetRequiredService<MarkKeDbContext>(); var r = new SysRole { RoleName = "簽核測試" + a, RoleKey = "wf" + a, Status = "0", DelFlag = "0", DataScope = "1" }; db.SysRoles.Add(r); await db.SaveChangesAsync(); db.SysUserRoles.AddRange(new SysUserRole { UserId = a, RoleId = r.RoleId }, new SysUserRole { UserId = b, RoleId = r.RoleId }); await db.SaveChangesAsync(); return r.RoleId; });
        var post = await InScope(c, async sp => { var db = sp.GetRequiredService<MarkKeDbContext>(); var p = new SysPost { PostCode = "wf" + a, PostName = "測試職務" + a, PostSort = 1, Status = "0" }; db.SysPosts.Add(p); await db.SaveChangesAsync(); db.SysUserPosts.AddRange(new SysUserPost { UserId = b, PostId = p.PostId }, new SysUserPost { UserId = d, PostId = p.PostId }); await db.SaveChangesAsync(); return p.PostId; });

        var g = Chain(
            Ap("role", "all", new ApproverSpec { Type = ApproverTypes.Role, RoleId = role }, U(a)),                                           // a 重複 → 只有一個待辦
            Ap("post", "all", new ApproverSpec { Type = ApproverTypes.Post, PostId = post }),                                                  // b、d
            Ap("deptpost", "all", new ApproverSpec { Type = ApproverTypes.DeptPost, DeptId = 104, PostId = post }),                          // 只有 d（在 104）
            Ap("field", "all", new ApproverSpec { Type = ApproverTypes.Field, Field = "reviewer" }));
        var init = await NewUser(c, "起單", 105);
        var inst = await Start(c, await Publish(c, g), init, new() { ["reviewer"] = boss });

        Assert.Equal(new[] { a, b }.OrderBy(x => x), (await Pending(c, inst.InstanceId)).Select(t => t.AssigneeId).OrderBy(x => x));
        await Approve(c, inst.InstanceId, a); await Approve(c, inst.InstanceId, b);
        Assert.Equal(new[] { b, d }.OrderBy(x => x), (await Pending(c, inst.InstanceId)).Select(t => t.AssigneeId).OrderBy(x => x));
        await Approve(c, inst.InstanceId, b); await Approve(c, inst.InstanceId, d);
        Assert.Equal(d, Assert.Single(await Pending(c, inst.InstanceId)).AssigneeId);
        await Approve(c, inst.InstanceId, d);
        Assert.Equal(boss, Assert.Single(await Pending(c, inst.InstanceId)).AssigneeId);
        await Approve(c, inst.InstanceId, boss);
        Assert.Equal(WfInstanceStatus.Approved, (await Inst(c, inst.InstanceId)).Status);
    }

    // ================================================================ 會簽（全部）、或簽（任一）、比例
    [Fact]
    public async Task Countersign_modes_all_any_and_ratio()
    {
        var c = NewCtx();
        var u = new List<long>(); for (var i = 0; i < 3; i++) u.Add(await NewUser(c, "簽" + i, 103));
        var init = await NewUser(c, "起單", 105);
        var who = u.Select(U).ToArray();

        // 全部同意：缺一個不過；每個人表態都通知
        var all = await Start(c, await Publish(c, Chain(Ap("n", "all", who))), init);
        await Approve(c, all.InstanceId, u[0]); await Approve(c, all.InstanceId, u[1]);
        Assert.Equal(WfInstanceStatus.Running, (await Inst(c, all.InstanceId)).Status);
        Assert.Equal(2, c.Notes.Of("wf.vote").Count(p => p["instanceId"] == all.InstanceId.ToString()));
        await Approve(c, all.InstanceId, u[2]);
        Assert.Equal(WfInstanceStatus.Approved, (await Inst(c, all.InstanceId)).Status);

        // 或簽：一人同意即過，其他人的待辦被取消
        var any = await Start(c, await Publish(c, Chain(Ap("n", "any", who))), init);
        await Approve(c, any.InstanceId, u[1]);
        Assert.Equal(WfInstanceStatus.Approved, (await Inst(c, any.InstanceId)).Status);
        Assert.Equal(2, await InScope(c, sp => sp.GetRequiredService<WorkflowDbContext>().Tasks.CountAsync(t => t.InstanceId == any.InstanceId && t.Status == "cancelled")));

        // 比例 60%：3 人要 2 人
        var ratioNode = Ap("n", "ratio", who); ratioNode.Ratio = 60;
        var ratio = await Start(c, await Publish(c, Chain(ratioNode)), init);
        await Approve(c, ratio.InstanceId, u[0]);
        Assert.Equal(WfInstanceStatus.Running, (await Inst(c, ratio.InstanceId)).Status);
        await Approve(c, ratio.InstanceId, u[2]);
        Assert.Equal(WfInstanceStatus.Approved, (await Inst(c, ratio.InstanceId)).Status);

        // 會簽中任何人否決 → 整張單否決
        var rej = await Start(c, await Publish(c, Chain(Ap("n", "all", who))), init);
        await Act(c, (await TaskOf(c, rej.InstanceId, u[0])).TaskId, u[0], WfActions.Reject, "不行");
        Assert.Equal(WfInstanceStatus.Rejected, (await Inst(c, rej.InstanceId)).Status);
        Assert.Empty(await Pending(c, rej.InstanceId));
    }

    // ================================================================ 並簽
    [Fact]
    public async Task Parallel_branches_run_together_and_the_join_waits_for_all()
    {
        var c = NewCtx();
        var legal = await NewUser(c, "法務", 103); var fin = await NewUser(c, "財務", 106); var ceo = await NewUser(c, "總經理", 100); var init = await NewUser(c, "起單", 105);
        var g = new WfGraph
        {
            Nodes = { Start(), new WfNode { Id = "split", Type = WfNodeTypes.ParallelSplit, Name = "分流" }, Ap("legal", "all", U(legal)), Ap("fin", "all", U(fin)),
                      new WfNode { Id = "join", Type = WfNodeTypes.ParallelJoin, Name = "匯合" }, Ap("ceo", "all", U(ceo)), End() },
            Edges = { E("s", "split"), E("split", "legal"), E("split", "fin"), E("legal", "join"), E("fin", "join"), E("join", "ceo"), E("ceo", "e") }
        };
        var code = await Publish(c, g);

        var inst = await Start(c, code, init);
        Assert.Equal(new[] { legal, fin }.OrderBy(x => x), (await Pending(c, inst.InstanceId)).Select(t => t.AssigneeId).OrderBy(x => x));
        await Approve(c, inst.InstanceId, legal);
        Assert.Equal(fin, Assert.Single(await Pending(c, inst.InstanceId)).AssigneeId);                // 另一支還沒簽，不會往下
        await Approve(c, inst.InstanceId, fin);
        Assert.Equal(ceo, Assert.Single(await Pending(c, inst.InstanceId)).AssigneeId);
        await Approve(c, inst.InstanceId, ceo);
        Assert.Equal(WfInstanceStatus.Approved, (await Inst(c, inst.InstanceId)).Status);

        // 並簽時一支退回給起單人：另一支同時被取消
        var inst2 = await Start(c, code, init);
        await Act(c, (await TaskOf(c, inst2.InstanceId, legal)).TaskId, legal, WfActions.ReturnInitiator, "資料不齊");
        var returned = await Inst(c, inst2.InstanceId);
        Assert.Equal(WfInstanceStatus.Returned, returned.Status);
        var only = Assert.Single(await Pending(c, inst2.InstanceId));
        Assert.Equal(init, only.AssigneeId); Assert.Equal(WfTaskKind.Resubmit, only.Kind);
        Assert.Equal("initiator", c.Notes.Of("wf.returned").Last()["returnTo"]);
    }

    // ================================================================ 條件分支
    [Fact]
    public async Task Exclusive_gateway_routes_by_form_data_and_pauses_without_a_match()
    {
        var c = NewCtx();
        var boss = await NewUser(c, "經理", 103); var director = await NewUser(c, "處長", 101); var init = await NewUser(c, "起單", 105);
        var g = new WfGraph
        {
            Nodes = { Start(), new WfNode { Id = "x", Type = WfNodeTypes.Exclusive, Name = "金額" }, Ap("director", "all", U(director)), Ap("boss", "all", U(boss)), End() },
            Edges = { E("s", "x"), E("x", "director", false, new WfCondition { Field = "amount", Op = "gt", Value = "10000" }), E("x", "boss", true), E("director", "e"), E("boss", "e") }
        };
        var code = await Publish(c, g);
        Assert.Equal(director, Assert.Single(await Pending(c, (await Start(c, code, init, new() { ["amount"] = 50000 })).InstanceId)).AssigneeId);
        Assert.Equal(boss, Assert.Single(await Pending(c, (await Start(c, code, init, new() { ["amount"] = 500 })).InstanceId)).AssigneeId);
        Assert.Equal(boss, Assert.Single(await Pending(c, (await Start(c, code, init, new() { ["amount"] = "9999.5" })).InstanceId)).AssigneeId);   // 字串數字也能比
        Assert.Equal(boss, Assert.Single(await Pending(c, (await Start(c, code, init)).InstanceId)).AssigneeId);                                     // 沒填欄位 → 其他情況

        // 沒有「其他情況」也沒有符合 → 暫停
        var noDefault = new WfGraph
        {
            Nodes = { Start(), new WfNode { Id = "x", Type = WfNodeTypes.Exclusive }, Ap("a", "all", U(boss)), Ap("b", "all", U(director)), End() },
            Edges = { E("s", "x"), E("x", "a", false, new WfCondition { Field = "kind", Op = "eq", Value = "A" }), E("x", "b", false, new WfCondition { Field = "kind", Op = "in", Value = "B, C" }), E("a", "e"), E("b", "e") }
        };
        var code2 = await Publish(c, noDefault);
        Assert.Equal(director, Assert.Single(await Pending(c, (await Start(c, code2, init, new() { ["kind"] = "c" })).InstanceId)).AssigneeId);
        var stuck = await Start(c, code2, init, new() { ["kind"] = "Z" });
        Assert.Equal(WfInstanceStatus.Paused, (await Inst(c, stuck.InstanceId)).Status);
    }

    // ================================================================ 退回上一關、退回起單人後重新送出
    [Fact]
    public async Task Return_to_previous_step_and_back_to_the_initiator_then_resubmit()
    {
        var c = NewCtx();
        var a = await NewUser(c, "一關", 103); var b = await NewUser(c, "二關", 103); var init = await NewUser(c, "起單", 105);
        var code = await Publish(c, Chain(Ap("a", "all", U(a)), Ap("b", "all", U(b))));
        var inst = await Start(c, code, init);

        await Approve(c, inst.InstanceId, a);
        await Act(c, (await TaskOf(c, inst.InstanceId, b)).TaskId, b, WfActions.ReturnPrevious, "請補資料");
        Assert.Equal(a, Assert.Single(await Pending(c, inst.InstanceId)).AssigneeId);                       // 回到上一關
        Assert.Equal("previous", c.Notes.Of("wf.returned").Last()["returnTo"]);
        Assert.Equal(WfInstanceStatus.Running, (await Inst(c, inst.InstanceId)).Status);

        // 第一關退回上一關：沒有上一關，等同退給起單人
        await Act(c, (await TaskOf(c, inst.InstanceId, a)).TaskId, a, WfActions.ReturnPrevious, "從頭來");
        Assert.Equal(WfInstanceStatus.Returned, (await Inst(c, inst.InstanceId)).Status);
        var resubmit = Assert.Single(await Pending(c, inst.InstanceId));
        Assert.Equal(init, resubmit.AssigneeId);
        await Assert.ThrowsAsync<MarkKe.Common.Exceptions.ServiceException>(() => Act(c, resubmit.TaskId, init, WfActions.Approve));       // 只能重新送出

        await Act(c, resubmit.TaskId, init, WfActions.Resubmit, "已補", data: new() { ["amount"] = 1 });
        Assert.Equal(WfInstanceStatus.Running, (await Inst(c, inst.InstanceId)).Status);
        Assert.Contains("\"amount\":1", (await Inst(c, inst.InstanceId)).DataJson);
        Assert.Equal(a, Assert.Single(await Pending(c, inst.InstanceId)).AssigneeId);                       // 從第一關重新開始
        await Approve(c, inst.InstanceId, a); await Approve(c, inst.InstanceId, b);
        Assert.Equal(WfInstanceStatus.Approved, (await Inst(c, inst.InstanceId)).Status);

        // 退回第二關後再往前走到結束：記錄與待辦都對得上
        var done = await InScope(c, sp => sp.GetRequiredService<WorkflowDbContext>().Tasks.AsNoTracking().Where(t => t.InstanceId == inst.InstanceId).ToListAsync());
        Assert.Contains(done, t => t.Status == "returned" && t.AssigneeId == b);
        Assert.DoesNotContain(done, t => t.Status == "pending");
    }

    // ================================================================ 起單人就是簽核人
    [Fact]
    public async Task When_the_initiator_is_the_approver_the_step_is_skipped_or_moves_up_a_level()
    {
        var c = NewCtx();
        var topDept = await NewDept(c, "總部", 100); var team = await NewDept(c, "小組", topDept);
        var head = await NewUser(c, "處長", topDept); var lead = await NewUser(c, "組長", team);
        await SetLeader(c, topDept, head); await SetLeader(c, team, lead);
        var next = await NewUser(c, "後續", 103);

        // skip：組長自己起單，第一關（自己部門主管 = 自己）略過，直接到下一關
        var skip = Ap("l", "all", Leader(1)); skip.SelfRule = "skip";
        var s = await Start(c, await Publish(c, Chain(skip, Ap("n", "all", U(next)))), lead);
        Assert.Equal(next, Assert.Single(await Pending(c, s.InstanceId)).AssigneeId);
        Assert.Contains(await InScope(c, sp => sp.GetRequiredService<WorkflowDbContext>().Logs.Where(l => l.InstanceId == s.InstanceId).Select(l => l.Action).ToListAsync()), a => a == "skip");

        // 只有一關而且被略過 → 直接核准
        var only = await Start(c, await Publish(c, Chain(skip)), lead);
        Assert.Equal(WfInstanceStatus.Approved, (await Inst(c, only.InstanceId)).Status);

        // up：改找上一級
        var up = Ap("l", "all", Leader(1)); up.SelfRule = "up";
        Assert.Equal(head, Assert.Single(await Pending(c, (await Start(c, await Publish(c, Chain(up)), lead)).InstanceId)).AssigneeId);

        // allow：自己簽自己
        var allow = Ap("l", "all", Leader(1)); allow.SelfRule = "allow";
        Assert.Equal(lead, Assert.Single(await Pending(c, (await Start(c, await Publish(c, Chain(allow)), lead)).InstanceId)).AssigneeId);

        // 沒設主管的部門：往上找第一個有主管的
        var noLeader = await NewDept(c, "無主管", topDept);
        var member = await NewUser(c, "成員", noLeader);
        Assert.Equal(head, Assert.Single(await Pending(c, (await Start(c, await Publish(c, Chain(Ap("l", "all", Leader(1)))), member)).InstanceId)).AssigneeId);
    }

    // ================================================================ 找不到簽核人 → 暫停、通知管理員、恢復
    [Fact]
    public async Task Missing_approver_pauses_the_flow_notifies_admins_and_can_be_resumed()
    {
        var c = NewCtx();
        var deptNoLeaderAnywhere = await NewDept(c, "孤島", 100);
        await SetLeader(c, 100, null);                                                              // 連最上層都沒主管
        var init = await NewUser(c, "起單", deptNoLeaderAnywhere);
        var fixer = await NewUser(c, "補位", 103);
        var code = await Publish(c, Chain(Ap("l", "all", Leader(1))));
        var inst = await Start(c, code, init);

        var paused = await Inst(c, inst.InstanceId);
        Assert.Equal(WfInstanceStatus.Paused, paused.Status);
        Assert.Contains("部門主管", paused.PauseReason);
        Assert.Empty(await Pending(c, inst.InstanceId));
        Assert.Single(c.Notes.Of("wf.paused"));
        var direct = Assert.Single(c.Notes.Direct);                                                  // 沒有規則接事件時，仍直接通知管理員
        Assert.Contains(direct.Recipients, r => r.UserId == 1);
        Assert.Equal(NotifyChannels.InApp, Assert.Single(direct.Channels!));
        await Assert.ThrowsAsync<MarkKe.Common.Exceptions.ServiceException>(() => InScope(c, sp => sp.GetRequiredService<IWorkflowService>().ResumeAsync(inst.InstanceId, 1, null)));   // 組織沒補，重找仍是暫停
        Assert.Equal(WfInstanceStatus.Paused, (await Inst(c, inst.InstanceId)).Status);

        // 管理員直接指定簽核人
        await InScope(c, sp => sp.GetRequiredService<IWorkflowService>().ResumeAsync(inst.InstanceId, 1, [fixer]));
        Assert.Equal(WfInstanceStatus.Running, (await Inst(c, inst.InstanceId)).Status);
        await Approve(c, inst.InstanceId, fixer);
        Assert.Equal(WfInstanceStatus.Approved, (await Inst(c, inst.InstanceId)).Status);
    }

    // ================================================================ 轉交、加簽
    [Fact]
    public async Task Transfer_and_add_sign_hand_the_task_to_other_people_and_come_back()
    {
        var c = NewCtx();
        var a = await NewUser(c, "原簽核", 103); var b = await NewUser(c, "轉交給", 103); var x = await NewUser(c, "加簽甲", 103); var y = await NewUser(c, "加簽乙", 103); var init = await NewUser(c, "起單", 105);
        var inst = await Start(c, await Publish(c, Chain(Ap("a", "all", U(a)))), init);

        // 轉交
        var t = await TaskOf(c, inst.InstanceId, a);
        await Assert.ThrowsAsync<MarkKe.Common.Exceptions.ServiceException>(() => Act(c, t.TaskId, a, WfActions.Transfer, to: a));          // 不能轉給自己
        await Assert.ThrowsAsync<MarkKe.Common.Exceptions.ServiceException>(() => Act(c, t.TaskId, a, WfActions.Transfer, to: 99999));
        await Act(c, t.TaskId, a, WfActions.Transfer, "請你處理", to: b);
        Assert.Equal(b, Assert.Single(await Pending(c, inst.InstanceId)).AssigneeId);
        Assert.Equal(b.ToString(), Assert.Single(c.Notes.Of("wf.transferred"))["assigneeId"]);
        Assert.Equal(a.ToString(), c.Notes.Of("wf.transferred").Single()["fromUserId"]);

        // 加簽：b 找 x、y 先簽，b 的待辦暫停；兩人都簽完 b 才恢復
        var tb = await TaskOf(c, inst.InstanceId, b);
        await Assert.ThrowsAsync<MarkKe.Common.Exceptions.ServiceException>(() => Act(c, tb.TaskId, b, WfActions.AddSign, users: []));
        await Act(c, tb.TaskId, b, WfActions.AddSign, "幫我看", users: [x, y]);
        Assert.Equal(new[] { x, y }.OrderBy(i => i), (await Pending(c, inst.InstanceId)).Select(p => p.AssigneeId).OrderBy(i => i));
        Assert.Equal(2, c.Notes.Of("wf.addsign").Count());
        await Assert.ThrowsAsync<MarkKe.Common.Exceptions.ServiceException>(() => Act(c, tb.TaskId, b, WfActions.Approve));              // 等加簽的人，現在還不能簽
        var tx = await TaskOf(c, inst.InstanceId, x);
        await Assert.ThrowsAsync<MarkKe.Common.Exceptions.ServiceException>(() => Act(c, tx.TaskId, x, WfActions.Reject));              // 加簽的人不能否決或再加簽
        await Assert.ThrowsAsync<MarkKe.Common.Exceptions.ServiceException>(() => Act(c, tx.TaskId, x, WfActions.AddSign, users: [a]));
        await Act(c, tx.TaskId, x, WfActions.Approve, "OK");
        Assert.Equal(y, Assert.Single(await Pending(c, inst.InstanceId)).AssigneeId);                                                       // 還在等 y
        await Act(c, (await TaskOf(c, inst.InstanceId, y)).TaskId, y, WfActions.ReturnPrevious, "有疑問");                                    // 加簽的人退回 = 丟回給原簽核人
        Assert.Equal(b, Assert.Single(await Pending(c, inst.InstanceId)).AssigneeId);
        Assert.Equal(WfInstanceStatus.Running, (await Inst(c, inst.InstanceId)).Status);                                                     // 流程本身沒被退回
        await Approve(c, inst.InstanceId, b);
        Assert.Equal(WfInstanceStatus.Approved, (await Inst(c, inst.InstanceId)).Status);                                                    // 加簽的人不影響「全部同意」的計算
    }

    // ================================================================ 撤回、逾時、版本
    [Fact]
    public async Task Withdraw_overdue_reminders_and_published_versions()
    {
        var c = NewCtx();
        var a = await NewUser(c, "簽核", 103); var init = await NewUser(c, "起單", 105); var other = await NewUser(c, "路人", 105);
        var timed = Ap("a", "all", U(a)); timed.TimeoutHours = 1;
        var code = await Publish(c, Chain(timed));
        var inst = await Start(c, code, init);

        // 撤回：只有起單人
        await Assert.ThrowsAsync<MarkKe.Common.Exceptions.ServiceException>(() => InScope(c, sp => sp.GetRequiredService<IWorkflowService>().WithdrawAsync(inst.InstanceId, other, null)));

        // 逾時：把期限調成過去，只提醒一次
        Assert.Equal(0, await InScope(c, sp => sp.GetRequiredService<IWorkflowService>().ProcessOverdueAsync()));
        await InScope(c, async sp => { var db = sp.GetRequiredService<WorkflowDbContext>(); foreach (var t in db.Tasks.Where(t => t.InstanceId == inst.InstanceId)) t.DueTime = DateTime.UtcNow.AddMinutes(-5); await db.SaveChangesAsync(); });
        Assert.Equal(1, await InScope(c, sp => sp.GetRequiredService<IWorkflowService>().ProcessOverdueAsync()));
        Assert.Equal(0, await InScope(c, sp => sp.GetRequiredService<IWorkflowService>().ProcessOverdueAsync()));
        Assert.Equal(a.ToString(), Assert.Single(c.Notes.Of("wf.overdue"))["assigneeId"]);

        await InScope(c, sp => sp.GetRequiredService<IWorkflowService>().WithdrawAsync(inst.InstanceId, init, "不需要了"));
        Assert.Equal(WfInstanceStatus.Withdrawn, (await Inst(c, inst.InstanceId)).Status);
        Assert.Empty(await Pending(c, inst.InstanceId));
        Assert.Contains(c.Listener.Done, d => d.Id == inst.InstanceId && d.Result == "withdrawn");
        await Assert.ThrowsAsync<MarkKe.Common.Exceptions.ServiceException>(() => InScope(c, sp => sp.GetRequiredService<IWorkflowService>().WithdrawAsync(inst.InstanceId, init, null)));

        // 找不到的流程、未發布的流程不能起單
        await Assert.ThrowsAsync<MarkKe.Common.Exceptions.ServiceException>(() => Start(c, "no-such-flow", init));
    }

    // ================================================================ HTTP：定義的儲存／發布／匯出，以及起單到簽核
    [Fact]
    public async Task Definition_api_validates_on_publish_versions_flows_and_protects_instance_details()
    {
        var c = NewCtx();
        var admin = await c.App.CreateAdminClientAsync2();
        var approver = await NewUser(c, "簽核", 103);

        var good = new { nodes = new object[] { new { id = "s", type = "start", name = "開始" }, new { id = "a", type = "approval", name = "簽核", mode = "all", approvers = new[] { new { type = "user", userId = approver } } }, new { id = "e", type = "end", name = "結束" } },
                         edges = new object[] { new { from = "s", to = "a" }, new { from = "a", to = "e" } } };
        var code = "api" + Interlocked.Increment(ref _seq);
        var saved = await J(await admin.PostAsJsonAsync("/wf/definition", new { code, name = "API 流程", graph = good }));
        Assert.Equal(200, saved.GetProperty("code").GetInt32());
        var id = saved.GetProperty("data").GetProperty("definitionId").GetInt64();

        // 草稿可以不完整，發布才檢查
        var broken = new { nodes = new object[] { new { id = "s", type = "start" } }, edges = Array.Empty<object>() };
        Assert.Equal(200, (await J(await admin.PostAsJsonAsync("/wf/definition", new { code, name = "API 流程", graph = broken }))).GetProperty("code").GetInt32());
        var pub = await J(await admin.PostAsync($"/wf/definition/{id}/publish", null));
        Assert.Equal(500, pub.GetProperty("code").GetInt32());
        Assert.Contains("結束節點", pub.GetProperty("msg").GetString());
        Assert.Equal(500, (await J(await admin.PostAsJsonAsync("/wf/definition", new { code = "bad code", name = "x", graph = good }))).GetProperty("code").GetInt32());
        Assert.Equal(500, (await J(await admin.PostAsJsonAsync("/wf/instance", new { definitionCode = code, title = "還沒發布" }))).GetProperty("code").GetInt32());

        Assert.Equal(200, (await J(await admin.PostAsJsonAsync("/wf/definition", new { code, name = "API 流程", graph = good }))).GetProperty("code").GetInt32());
        Assert.Equal(200, (await J(await admin.PostAsync($"/wf/definition/{id}/publish", null))).GetProperty("code").GetInt32());
        Assert.Equal(500, (await J(await admin.PostAsync($"/wf/definition/{id}/publish", null))).GetProperty("code").GetInt32());        // 已發布不能再發布
        Assert.Equal(500, (await J(await admin.DeleteAsync($"/wf/definition/{id}"))).GetProperty("code").GetInt32());                      // 已發布不能刪

        // 起單（admin 自己）→ 指定給 approver；進行中的單固定用起單時的版本
        var started = await J(await admin.PostAsJsonAsync("/wf/instance", new { definitionCode = code, title = "API 起單", data = new { amount = 5 }, businessKey = "ORD-1" }));
        Assert.Equal(200, started.GetProperty("code").GetInt32());
        var instId = started.GetProperty("data").GetProperty("instanceId").GetInt64();
        var v2 = await J(await admin.PostAsJsonAsync("/wf/definition", new { code, name = "API 流程", graph = good }));
        Assert.Equal(2, v2.GetProperty("data").GetProperty("version").GetInt32());                                                         // 發布後再儲存 = 新版本草稿

        var mine = await J(await admin.GetAsync("/wf/instance/mine"));
        Assert.Contains(mine.GetProperty("rows").EnumerateArray(), r => r.GetProperty("instanceId").GetInt64() == instId);
        var detail = (await J(await admin.GetAsync("/wf/instance/" + instId))).GetProperty("data");
        Assert.Equal("ORD-1", detail.GetProperty("businessKey").GetString());
        Assert.Equal(5, detail.GetProperty("data").GetProperty("amount").GetInt32());
        Assert.Equal(approver, detail.GetProperty("tasks")[0].GetProperty("assigneeId").GetInt64());

        // 可起單清單：只含已發布的流程
        var startable = (await J(await admin.GetAsync("/wf/startable"))).GetProperty("data");
        Assert.Contains(startable.EnumerateArray(), s => s.GetProperty("code").GetString() == code);

        // 匯出
        var exp = (await J(await admin.GetAsync($"/wf/definition/{id}/export"))).GetProperty("data");
        Assert.Equal("markke-workflow/1", exp.GetProperty("format").GetString());
        Assert.Equal(3, exp.GetProperty("graph").GetProperty("nodes").GetArrayLength());

        // 未登入
        Assert.Equal(401, (await J(await c.App.CreateClient().GetAsync("/wf/todo"))).GetProperty("code").GetInt32());
        Assert.Equal(401, (await J(await c.App.CreateClient().GetAsync("/wf/definition/list"))).GetProperty("code").GetInt32());
    }

    [Fact]
    public async Task Preview_approvers_shows_who_each_step_would_reach_and_keeps_layout_coordinates()
    {
        var c = NewCtx();
        var admin = await c.App.CreateAdminClientAsync2();
        var leader = await NewUser(c, "預覽主管", 103);
        var dept = await NewDept(c, "預覽部", 100, leader);
        var init = await NewUser(c, "預覽起單", dept);
        var lonely = await NewDept(c, "預覽孤島", 100);
        await SetLeader(c, 100, null);
        var init2 = await NewUser(c, "孤島成員", lonely);
        var graph = new { nodes = new object[] { new { id = "s", type = "start", x = 10, y = 20 }, new { id = "a", type = "approval", name = "主管", mode = "all", approvers = new[] { new { type = "deptLeader", level = 1 } } }, new { id = "e", type = "end" } },
                          edges = new object[] { new { from = "s", to = "a" }, new { from = "a", to = "e" } } };

        var ok = (await J(await admin.PostAsJsonAsync("/wf/definition/preview-approvers", new { graph, initiatorId = init }))).GetProperty("data");
        Assert.Equal(leader, ok[0].GetProperty("users")[0].GetProperty("userId").GetInt64());
        var bad = (await J(await admin.PostAsJsonAsync("/wf/definition/preview-approvers", new { graph, initiatorId = init2 }))).GetProperty("data");
        Assert.False(string.IsNullOrEmpty(bad[0].GetProperty("problem").GetString()));

        var code = "lay" + Interlocked.Increment(ref _seq);
        var id = (await J(await admin.PostAsJsonAsync("/wf/definition", new { code, name = "座標", graph }))).GetProperty("data").GetProperty("definitionId").GetInt64();
        var back = (await J(await admin.GetAsync("/wf/definition/" + id))).GetProperty("data").GetProperty("graph").GetProperty("nodes")[0];
        Assert.Equal(10, back.GetProperty("x").GetInt32());
    }

    [Fact]
    public async Task Default_notifications_are_created_once_and_deliver_in_app_messages()
    {
        var c = NewCtx(fakeNotifier: false);
        var admin = await c.App.CreateAdminClientAsync2();

        var first = (await J(await admin.PostAsync("/wf/definition/default-notifications", null))).GetProperty("data");
        Assert.Equal(8, first.GetProperty("templatesAdded").GetInt32());
        Assert.Equal(8, first.GetProperty("rulesAdded").GetInt32());
        var again = (await J(await admin.PostAsync("/wf/definition/default-notifications", null))).GetProperty("data");
        Assert.Equal(0, again.GetProperty("templatesAdded").GetInt32());
        Assert.Equal(0, again.GetProperty("rulesAdded").GetInt32());
        Assert.Equal(8, again.GetProperty("skipped").GetInt32());

        var approver = await NewUser(c, "預設通知簽核", 103); var init = await NewUser(c, "預設通知起單", 105);
        var code = await Publish(c, Chain(Ap("a", "all", U(approver))));
        var inst = await Start(c, code, init, title: "預設通知單");

        async Task<List<NotifyInbox>> Inbox(long user) => await InScope(c, sp => sp.GetRequiredService<NotifyDbContext>().Inbox.AsNoTracking().Where(m => m.UserId == user).ToListAsync());
        var todo = Assert.Single(await Inbox(approver));
        Assert.Equal("待辦：預設通知單", todo.Title);
        Assert.Equal($"/workflow/todo?instanceId={inst.InstanceId}", todo.Link);
        Assert.Empty(await Inbox(init));                                          // 起單通知預設停用

        await Approve(c, inst.InstanceId, approver);
        var done = Assert.Single(await Inbox(init));
        Assert.Contains("預設通知單", done.Title);
        Assert.Contains("核准", done.Title);
    }

    // ================================================================ 代理人、逾時自動處理、重新指派、版本
    private static Task SetDue(Ctx c, long taskId) => InScope(c, async sp =>
    {
        var db = sp.GetRequiredService<WorkflowDbContext>();
        (await db.Tasks.FirstAsync(x => x.TaskId == taskId)).DueTime = DateTime.UtcNow.AddMinutes(-5);
        await db.SaveChangesAsync();
    });

    private static Task<int> Overdue(Ctx c) => InScope(c, sp => sp.GetRequiredService<IWorkflowService>().ProcessOverdueAsync());

    [Fact]
    public async Task Delegates_receive_the_tasks_of_the_person_they_cover_for_within_the_period_and_flow()
    {
        var c = NewCtx();
        var boss = await NewUser(c, "委託人", 103); var sub = await NewUser(c, "代理人", 103); var init = await NewUser(c, "起單", 103);
        var code = await Publish(c, Chain(Ap("a", "all", U(boss))));
        var other = await Publish(c, Chain(Ap("a", "all", U(boss))));
        await InScope(c, async sp =>
        {
            var db = sp.GetRequiredService<WorkflowDbContext>();
            db.Delegations.Add(new WfDelegation { UserId = boss, DelegateId = sub, StartTime = DateTime.UtcNow.AddHours(-1), EndTime = DateTime.UtcNow.AddHours(1), DefinitionCode = code });
            db.Delegations.Add(new WfDelegation { UserId = init, DelegateId = sub, StartTime = DateTime.UtcNow.AddDays(1), EndTime = DateTime.UtcNow.AddDays(2) });      // 還沒開始
            await db.SaveChangesAsync();
        });
        var i1 = await Start(c, code, init);
        var t = (await Pending(c, i1.InstanceId)).Single();
        Assert.Equal(sub, t.AssigneeId); Assert.Equal(boss, t.OriginalAssigneeId);
        await Act(c, t.TaskId, sub, WfActions.Approve);
        Assert.Equal(WfInstanceStatus.Approved, (await Inst(c, i1.InstanceId)).Status);

        var i2 = await Start(c, other, init);                                     // 其他流程不代理
        Assert.Equal(boss, (await Pending(c, i2.InstanceId)).Single().AssigneeId);

        // 代理人已經是同一關的簽核人：不重複
        var both = await Publish(c, Chain(Ap("a", "all", U(boss), U(sub))));
        var i3 = await Start(c, both, init);
        Assert.Equal(2, (await Pending(c, i3.InstanceId)).Count);
    }

    [Fact]
    public async Task Delegation_can_be_managed_through_the_api_by_its_owner()
    {
        var c = NewCtx();
        var admin = await c.App.CreateAdminClientAsync2();
        var sub = await NewUser(c, "API代理", 103);
        var bad = await J(await admin.PostAsJsonAsync("/wf/delegation", new { delegateId = 1, startTime = DateTime.UtcNow, endTime = DateTime.UtcNow.AddDays(1) }));
        Assert.Contains("自己", bad.GetProperty("msg").GetString());
        var ok = await J(await admin.PostAsJsonAsync("/wf/delegation", new { delegateId = sub, startTime = DateTime.UtcNow, endTime = DateTime.UtcNow.AddDays(1) }));
        Assert.Equal(200, ok.GetProperty("code").GetInt32());
        var list = (await J(await admin.GetAsync("/wf/delegation/mine"))).GetProperty("data");
        Assert.Equal(sub, list[0].GetProperty("delegateId").GetInt64());
        Assert.Equal(200, (await J(await admin.DeleteAsync("/wf/delegation/" + list[0].GetProperty("delegationId").GetInt64()))).GetProperty("code").GetInt32());
    }

    [Theory]
    [InlineData("approve", WfInstanceStatus.Approved)]
    [InlineData("reject", WfInstanceStatus.Rejected)]
    [InlineData("returnInitiator", "returned")]
    public async Task Overdue_tasks_are_handled_automatically_as_configured(string action, string expected)
    {
        var c = NewCtx();
        var boss = await NewUser(c, "逾時簽核", 103); var init = await NewUser(c, "逾時起單", 103);
        var node = Ap("a", "all", U(boss)); node.TimeoutHours = 1; node.TimeoutAction = action;
        var code = await Publish(c, Chain(node));
        var inst = await Start(c, code, init);
        await SetDue(c, (await Pending(c, inst.InstanceId)).Single().TaskId);
        Assert.Equal(1, await Overdue(c));
        Assert.Equal(expected, (await Inst(c, inst.InstanceId)).Status);
        if (action == "returnInitiator") Assert.Equal(init, (await Pending(c, inst.InstanceId)).Single().AssigneeId);
        var log = await InScope(c, sp => sp.GetRequiredService<WorkflowDbContext>().Logs.AsNoTracking().Where(l => l.InstanceId == inst.InstanceId).ToListAsync());
        Assert.Contains(log, l => l.Comment != null && l.Comment.Contains("逾時自動"));
        Assert.Equal(0, await Overdue(c));
    }

    [Fact]
    public async Task Overdue_escalation_transfers_to_the_next_department_leader_and_keeps_notifying_only_otherwise()
    {
        var c = NewCtx();
        var top = await NewUser(c, "上級主管", 103);
        var dept = await NewDept(c, "逾時部", 100, null);
        var parent = await NewDept(c, "逾時上層", 100, top);
        await InScope(c, async sp => { var db = sp.GetRequiredService<MarkKeDbContext>(); var d = await db.SysDepts.FirstAsync(x => x.DeptId == dept); d.ParentId = parent; d.Ancestors = (await db.SysDepts.FirstAsync(x => x.DeptId == parent)).Ancestors + "," + parent; await db.SaveChangesAsync(); });
        var worker = await NewUser(c, "逾時承辦", dept); var init = await NewUser(c, "逾時起單二", 103);
        var node = Ap("a", "all", U(worker)); node.TimeoutHours = 1; node.TimeoutAction = "escalate";
        var inst = await Start(c, await Publish(c, Chain(node)), init);
        await SetDue(c, (await Pending(c, inst.InstanceId)).Single().TaskId);
        await Overdue(c);
        Assert.Equal(top, (await Pending(c, inst.InstanceId)).Single().AssigneeId);

        // 只通知：單據維持原狀
        var n2 = Ap("a", "all", U(worker)); n2.TimeoutHours = 1;
        var i2 = await Start(c, await Publish(c, Chain(n2)), init);
        await SetDue(c, (await Pending(c, i2.InstanceId)).Single().TaskId);
        await Overdue(c);
        Assert.Equal(worker, (await Pending(c, i2.InstanceId)).Single().AssigneeId);
        Assert.Contains(c.Notes.Of("wf.overdue"), p => p["instanceId"] == i2.InstanceId.ToString());

        Assert.Contains(Chain(Ap("a", "all", U(1))).Also(g => { g.Nodes[1].TimeoutAction = "x"; }).Validate(), e => e.Contains("逾時處理"));
        Assert.Contains(Chain(Ap("a", "all", U(1))).Also(g => { g.Nodes[1].TimeoutAction = "approve"; }).Validate(), e => e.Contains("逾時時數"));
    }

    [Fact]
    public async Task Reassigning_hands_all_open_tasks_to_another_person_and_skips_conflicts()
    {
        var c = NewCtx();
        var gone = await NewUser(c, "離職者", 103); var heir = await NewUser(c, "接手者", 103); var init = await NewUser(c, "異動起單", 103);
        var code = await Publish(c, Chain(Ap("a", "all", U(gone))));
        var both = await Publish(c, Chain(Ap("a", "all", U(gone), U(heir))));
        var i1 = await Start(c, code, init); var i2 = await Start(c, both, init);
        var (moved, skipped) = await InScope(c, sp => sp.GetRequiredService<IWorkflowService>().ReassignAsync(gone, heir, 1, "離職交接"));
        Assert.Equal((1, 1), (moved, skipped));
        Assert.Equal(heir, (await Pending(c, i1.InstanceId)).Single().AssigneeId);
        Assert.Equal(2, (await Pending(c, i2.InstanceId)).Count);
        await Act(c, (await Pending(c, i1.InstanceId)).Single().TaskId, heir, WfActions.Approve);
        Assert.Equal(WfInstanceStatus.Approved, (await Inst(c, i1.InstanceId)).Status);
    }

    [Fact]
    public async Task Running_instances_stay_on_the_flow_version_they_started_with()
    {
        var c = NewCtx();
        var a = await NewUser(c, "版本甲", 103); var b = await NewUser(c, "版本乙", 103); var init = await NewUser(c, "版本起單", 103);
        var code = await Publish(c, Chain(Ap("a", "all", U(a))));
        var old = await Start(c, code, init);
        await InScope(c, async sp =>                                       // 發布第二版：多一關
        {
            var db = sp.GetRequiredService<WorkflowDbContext>();
            foreach (var d in await db.Definitions.Where(x => x.Code == code).ToListAsync()) d.Status = "2";
            db.Definitions.Add(new WfDefinition { Code = code, Name = "v2", Version = 2, Status = "1", GraphJson = Chain(Ap("a", "all", U(a)), Ap("b", "all", U(b))).ToJson(), PublishTime = DateTime.UtcNow });
            await db.SaveChangesAsync();
        });
        var fresh = await Start(c, code, init);
        Assert.Equal(2, fresh.Version);
        await Approve(c, old.InstanceId, a);
        Assert.Equal(WfInstanceStatus.Approved, (await Inst(c, old.InstanceId)).Status);                  // 舊單照舊版：一關就結束
        await Approve(c, fresh.InstanceId, a);
        Assert.Equal(WfInstanceStatus.Running, (await Inst(c, fresh.InstanceId)).Status);                // 新單走兩關
        await Approve(c, fresh.InstanceId, b);
        Assert.Equal(WfInstanceStatus.Approved, (await Inst(c, fresh.InstanceId)).Status);
    }

    [Fact]
    public async Task Phrases_and_signature_are_personal_and_the_report_summarises_flows_nodes_and_stuck_tasks()
    {
        var c = NewCtx();
        var admin = await c.App.CreateAdminClientAsync2();

        // 片語：去空白、去重、限制數量
        Assert.Equal(200, (await J(await admin.PutAsJsonAsync("/wf/phrase/mine", new { phrases = new[] { " 同意 ", "同意", "請補附件", "" } }))).GetProperty("code").GetInt32());
        Assert.Equal(["同意", "請補附件"], (await J(await admin.GetAsync("/wf/phrase/mine"))).GetProperty("data").EnumerateArray().Select(x => x.GetString()!).ToArray());
        Assert.Contains("30", (await J(await admin.PutAsJsonAsync("/wf/phrase/mine", new { phrases = Enumerable.Range(0, 31).Select(n => "句" + n) }))).GetProperty("msg").GetString());

        // 簽名：只收 PNG／JPEG 的 data URL，大小限制，可清除
        Assert.Contains("PNG", (await J(await admin.PutAsJsonAsync("/wf/signature/mine", new { image = "data:text/html;base64,AAAA" }))).GetProperty("msg").GetString());
        Assert.Contains("太大", (await J(await admin.PutAsJsonAsync("/wf/signature/mine", new { image = "data:image/png;base64," + new string('A', 300_000) }))).GetProperty("msg").GetString());
        var png = "data:image/png;base64," + Convert.ToBase64String(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 });
        Assert.Equal(200, (await J(await admin.PutAsJsonAsync("/wf/signature/mine", new { image = png }))).GetProperty("code").GetInt32());
        Assert.Equal(png, (await J(await admin.GetAsync("/wf/signature/mine"))).GetProperty("data").GetString());

        // 報表
        var boss = await NewUser(c, "報表簽核", 103); var init = await NewUser(c, "報表起單", 103);
        var node = Ap("a", "all", U(boss)); node.TimeoutHours = 1;
        var code = await Publish(c, Chain(node));
        var done = await Start(c, code, init); await Approve(c, done.InstanceId, boss);
        var waiting = await Start(c, code, init);
        await SetDue(c, (await Pending(c, waiting.InstanceId)).Single().TaskId);

        var r = (await J(await admin.GetAsync($"/wf/report?code={code}"))).GetProperty("data");
        Assert.Equal(2, r.GetProperty("total").GetInt32());
        var flow = r.GetProperty("byFlow")[0];
        Assert.Equal(1, flow.GetProperty("approved").GetInt32()); Assert.Equal(1, flow.GetProperty("running").GetInt32());
        var n = r.GetProperty("byNode")[0];
        Assert.Equal(2, n.GetProperty("tasks").GetInt32()); Assert.Equal(1, n.GetProperty("pending").GetInt32());
        Assert.Equal(50.0, n.GetProperty("overdueRate").GetDouble());                                 // 一筆已過期限未處理
        Assert.Equal(waiting.InstanceId, r.GetProperty("stuck")[0].GetProperty("instanceId").GetInt64());
        Assert.Equal(1, r.GetProperty("byUser")[0].GetProperty("count").GetInt32());

        var detail = (await J(await admin.GetAsync("/wf/instance/" + done.InstanceId))).GetProperty("data");
        Assert.Equal(JsonValueKind.Object, detail.GetProperty("signatures").ValueKind);
    }

    // ---------------------------------------------------------------- 子流程
    private static WfNode Sub(string id, string code, string onReject = "reject", bool copyBack = false)
        => new() { Id = id, Type = WfNodeTypes.SubProcess, Name = id, SubDefinitionCode = code, SubOnReject = onReject, SubCopyBack = copyBack };

    private static Task<List<WfInstance>> Children(Ctx c, long parentId) => InScope(c, sp => sp.GetRequiredService<WorkflowDbContext>().Instances.AsNoTracking().Where(i => i.ParentInstanceId == parentId).OrderBy(i => i.InstanceId).ToListAsync());

    [Fact]
    public async Task A_subprocess_runs_as_its_own_instance_and_approval_lets_the_parent_continue()
    {
        var c = NewCtx();
        var init = await NewUser(c, "子流程起單", 103); var subBoss = await NewUser(c, "子流程簽核", 103); var last = await NewUser(c, "主流程最後", 103);
        var subCode = await Publish(c, Chain(Ap("sa", "all", U(subBoss))));
        var main = await Publish(c, Chain(Sub("sub", subCode), Ap("fin", "all", U(last))));
        var inst = await Start(c, main, init, new() { ["amount"] = 100 });

        Assert.Empty(await Pending(c, inst.InstanceId));                       // 主單在等子單，自己沒有待辦
        var kid = Assert.Single(await Children(c, inst.InstanceId));
        Assert.Equal(init, kid.InitiatorId);                                    // 起單人沿用
        Assert.Null(kid.BusinessKey);
        Assert.Contains("\"amount\":100", kid.DataJson);                        // 表單資料複製過去
        Assert.Equal(subBoss, Assert.Single(await Pending(c, kid.InstanceId)).AssigneeId);

        await Approve(c, kid.InstanceId, subBoss);
        Assert.Equal(WfInstanceStatus.Approved, (await Inst(c, kid.InstanceId)).Status);
        Assert.Equal(last, Assert.Single(await Pending(c, inst.InstanceId)).AssigneeId);   // 主單往下走
        await Approve(c, inst.InstanceId, last);
        Assert.Equal(WfInstanceStatus.Approved, (await Inst(c, inst.InstanceId)).Status);
        Assert.Equal(2, c.Listener.Done.Count(f => f.Item1 == inst.InstanceId || f.Item1 == kid.InstanceId));
    }

    [Theory]
    [InlineData("reject", "rejected")]
    [InlineData("return", "returned")]
    public async Task A_rejected_subprocess_rejects_or_returns_the_parent_as_configured(string onReject, string expected)
    {
        var c = NewCtx();
        var init = await NewUser(c, "子否決起單", 103); var subBoss = await NewUser(c, "子否決簽核", 103);
        var subCode = await Publish(c, Chain(Ap("sa", "all", U(subBoss))));
        var inst = await Start(c, await Publish(c, Chain(Sub("sub", subCode, onReject))), init);
        var kid = Assert.Single(await Children(c, inst.InstanceId));

        await Act(c, (await TaskOf(c, kid.InstanceId, subBoss)).TaskId, subBoss, WfActions.Reject, "不行");
        Assert.Equal(expected, (await Inst(c, inst.InstanceId)).Status);
        if (onReject == "return")
        {
            // 退回起單人後重新送出，會重新起一張新的子單；舊的子單維持否決
            var resubmit = Assert.Single(await Pending(c, inst.InstanceId));
            Assert.Equal(init, resubmit.AssigneeId);
            await Act(c, resubmit.TaskId, init, WfActions.Resubmit);
            var kids = await Children(c, inst.InstanceId);
            Assert.Equal(2, kids.Count);
            Assert.Equal(WfInstanceStatus.Rejected, kids[0].Status);
            Assert.Equal(WfInstanceStatus.Running, kids[1].Status);
        }
    }

    [Fact]
    public async Task Withdrawing_or_returning_the_parent_withdraws_open_subprocess_instances_and_a_late_child_result_is_ignored()
    {
        var c = NewCtx();
        var init = await NewUser(c, "撤回起單", 103); var subBoss = await NewUser(c, "撤回子簽核", 103); var boss = await NewUser(c, "撤回並簽", 103);
        var subCode = await Publish(c, Chain(Ap("sa", "all", U(subBoss))));
        var g = new WfGraph();
        g.Nodes.AddRange([Start(), new WfNode { Id = "p", Type = WfNodeTypes.ParallelSplit, Name = "分流" }, Sub("sub", subCode), Ap("b", "all", U(boss)), new WfNode { Id = "j", Type = WfNodeTypes.ParallelJoin, Name = "匯合" }, End()]);
        g.Edges.AddRange([E("s", "p"), E("p", "sub"), E("p", "b"), E("sub", "j"), E("b", "j"), E("j", "e")]);
        var inst = await Start(c, await Publish(c, g), init);
        var kid = Assert.Single(await Children(c, inst.InstanceId));

        // 並簽的另一支「退回起單人」→ 主單這一關被取消，子單一併撤回
        await Act(c, (await TaskOf(c, inst.InstanceId, boss)).TaskId, boss, WfActions.ReturnInitiator, "退");
        Assert.Equal(WfInstanceStatus.Returned, (await Inst(c, inst.InstanceId)).Status);
        Assert.Equal(WfInstanceStatus.Withdrawn, (await Inst(c, kid.InstanceId)).Status);
        Assert.Empty(await Pending(c, kid.InstanceId));

        // 撤回主單：新起的子單也一併撤回
        await Act(c, (await Pending(c, inst.InstanceId)).Single().TaskId, init, WfActions.Resubmit);
        var kid2 = (await Children(c, inst.InstanceId)).Last();
        Assert.Equal(WfInstanceStatus.Running, kid2.Status);
        await InScope(c, sp => sp.GetRequiredService<IWorkflowService>().WithdrawAsync(inst.InstanceId, init, "不要了"));
        Assert.Equal(WfInstanceStatus.Withdrawn, (await Inst(c, kid2.InstanceId)).Status);
        Assert.Equal(WfInstanceStatus.Withdrawn, (await Inst(c, inst.InstanceId)).Status);
    }

    [Fact]
    public async Task Subprocess_data_comes_back_only_when_asked_and_a_missing_or_too_deep_subprocess_pauses_the_parent()
    {
        var c = NewCtx();
        var init = await NewUser(c, "帶回起單", 103); var subBoss = await NewUser(c, "帶回簽核", 103);
        var subCode = await Publish(c, Chain(Ap("sa", "all", U(subBoss))));

        var keep = await Start(c, await Publish(c, Chain(Sub("sub", subCode))), init, new() { ["note"] = "原值" });
        var back = await Start(c, await Publish(c, Chain(Sub("sub", subCode, copyBack: true))), init, new() { ["note"] = "原值" });
        foreach (var p in new[] { keep, back })
        {
            var kid = Assert.Single(await Children(c, p.InstanceId));
            await InScope(c, async sp => { var db = sp.GetRequiredService<WorkflowDbContext>(); var k = await db.Instances.FirstAsync(i => i.InstanceId == kid.InstanceId); k.DataJson = "{\"note\":\"子單改過\",\"extra\":1}"; await db.SaveChangesAsync(); });
            await Approve(c, kid.InstanceId, subBoss);
        }
        Assert.Contains("原值", (await Inst(c, keep.InstanceId)).DataJson);
        Assert.DoesNotContain("extra", (await Inst(c, keep.InstanceId)).DataJson);
        Assert.Contains("子單改過", (await Inst(c, back.InstanceId)).DataJson);
        Assert.Contains("extra", (await Inst(c, back.InstanceId)).DataJson);

        // 呼叫的流程不存在 → 主單暫停並說明原因
        var missing = await Start(c, await Publish(c, Chain(Sub("sub", "no-such-flow"))), init);
        var mi = await Inst(c, missing.InstanceId);
        Assert.Equal(WfInstanceStatus.Paused, mi.Status);
        Assert.Contains("no-such-flow", mi.PauseReason);

        // 巢狀超過 3 層 → 第 4 層的子單起不來，上一層暫停
        var code = await Publish(c, Chain(Ap("sa", "all", U(subBoss))));
        for (var i = 0; i < 4; i++) code = await Publish(c, Chain(Sub("sub", code)));      // code 現在是「4 層巢狀」的最外層
        var deep = await Start(c, code, init);
        var level = deep; var depth = 0;
        while ((await Children(c, level.InstanceId)).FirstOrDefault() is { } next) { level = next; depth++; }
        Assert.Equal(WfNodeTypes.MaxSubDepth, depth);
        Assert.Equal(WfInstanceStatus.Paused, (await Inst(c, level.InstanceId)).Status);
        Assert.Contains("巢狀", (await Inst(c, level.InstanceId)).PauseReason);
    }

    [Fact]
    public async Task Publishing_checks_that_the_called_flow_exists_and_that_subprocesses_do_not_loop_or_nest_too_deep()
    {
        var c = NewCtx();
        var admin = await c.App.CreateAdminClientAsync2();
        var approver = await NewUser(c, "發布檢查", 103);
        object Flow(params object[] mid)
        {
            var ids = new[] { "s" }.Concat(mid.Select(m => (string)((dynamic)m).id)).Append("e").ToList();
            return new
            {
                nodes = new object[] { new { id = "s", type = "start", name = "開始" } }.Concat(mid).Append(new { id = "e", type = "end", name = "結束" }).ToArray(),
                edges = Enumerable.Range(0, ids.Count - 1).Select(i => (object)new { from = ids[i], to = ids[i + 1] }).ToArray()
            };
        }
        object Approval() => new { id = "a", type = "approval", name = "簽核", mode = "all", approvers = new[] { new { type = "user", userId = approver } } };
        object Call(string code) => new { id = "sub", type = "subprocess", name = "呼叫", subDefinitionCode = code, subOnReject = "reject" };
        async Task<JsonElement> SaveAndPublish(string code, object graph)
        {
            var saved = await J(await admin.PostAsJsonAsync("/wf/definition", new { code, name = code, graph }));
            Assert.Equal(200, saved.GetProperty("code").GetInt32());
            return await J(await admin.PostAsync($"/wf/definition/{saved.GetProperty("data").GetProperty("definitionId").GetInt64()}/publish", null));
        }
        var n = Interlocked.Increment(ref _seq);
        string A = $"loopA{n}", B = $"loopB{n}", Leaf = $"leaf{n}", Ghost = $"ghost{n}";

        var r = await SaveAndPublish(A, Flow(Call(Ghost)));                         // 呼叫沒發布的流程
        Assert.Equal(500, r.GetProperty("code").GetInt32());
        Assert.Contains("不存在或尚未發布", r.GetProperty("msg").GetString());

        r = await SaveAndPublish(A, Flow(Call(A)));                                 // 呼叫自己
        Assert.Equal(500, r.GetProperty("code").GetInt32());
        Assert.Contains("繞回", r.GetProperty("msg").GetString());

        Assert.Equal(200, (await SaveAndPublish(Leaf, Flow(Approval()))).GetProperty("code").GetInt32());
        Assert.Equal(200, (await SaveAndPublish(B, Flow(Call(Leaf)))).GetProperty("code").GetInt32());
        Assert.Equal(200, (await SaveAndPublish(A, Flow(Call(B)))).GetProperty("code").GetInt32());

        r = await SaveAndPublish(B, Flow(Call(A)));                                 // B → A → B 繞圈
        Assert.Equal(500, r.GetProperty("code").GetInt32());
        Assert.Contains("繞回", r.GetProperty("msg").GetString());

        // 太深：Leaf ← L1 ← L2 ← L3 ← L4（4 層）
        string prev = Leaf;
        for (var i = 1; i <= 3; i++) { var cur = $"deep{n}_{i}"; Assert.Equal(200, (await SaveAndPublish(cur, Flow(Call(prev)))).GetProperty("code").GetInt32()); prev = cur; }
        r = await SaveAndPublish($"deep{n}_4", Flow(Call(prev)));
        Assert.Equal(500, r.GetProperty("code").GetInt32());
        Assert.Contains("巢狀", r.GetProperty("msg").GetString());

        // 圖本身：沒選流程、否決處理不合法
        Assert.Contains(Chain(new WfNode { Id = "x", Type = WfNodeTypes.SubProcess, Name = "x" }).Validate(), e => e.Contains("沒有選擇要呼叫的流程"));
        Assert.Contains(Chain(Sub("x", "abc", "weird")).Validate(), e => e.Contains("否決處理"));
    }

    private static async Task<JsonElement> J(HttpResponseMessage r) => await r.Content.ReadFromJsonAsync<JsonElement>();
}

internal static class WorkflowTestHttp
{
    /// <summary>在衍生的測試主機上以 admin 登入（衍生主機的 token 與原主機不通用）。</summary>
    public static async Task<HttpClient> CreateAdminClientAsync2(this WebApplicationFactory<Program> app)
    {
        await PolicyTestHelper.SetAsync(app.Services, p => p.CaptchaEnabled = false);
        var client = app.CreateClient();
        var json = await (await client.PostAsJsonAsync("/login", new { username = "admin", password = "admin123", code = "", uuid = "" })).Content.ReadFromJsonAsync<JsonElement>();
        client.DefaultRequestHeaders.Authorization = new global::System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", json.GetProperty("token").GetString());
        return client;
    }
}

internal static class GraphTestExt
{
    public static WfGraph Also(this WfGraph g, Action<WfGraph> a) { a(g); return g; }
}
