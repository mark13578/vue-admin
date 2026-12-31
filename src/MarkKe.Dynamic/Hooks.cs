using MarkKe.Framework.Security;

namespace MarkKe.Dynamic;

/// <summary>自訂按鈕（顯示在列表每一列）。</summary>
public record DynamicAction(string Key, string Label, string? Confirm = null, string Type = "primary");

/// <summary>鉤子執行時帶的資料。<see cref="Row"/> 的鍵是欄位名，值已是欄位型別（字串、long、decimal、bool…）；儲存前改它，改的值就會被存進去。</summary>
public class DynamicContext
{
    public FormDef Form { get; init; } = null!;
    public string Table { get; init; } = "";
    public Dictionary<string, object?> Row { get; init; } = new();
    /// <summary>修改前的資料（新增時為 null）。</summary>
    public Dictionary<string, object?>? Old { get; init; }
    public bool IsNew => Old is null;
    public long? Id { get; set; }
    public LoginUser? User { get; init; }
    /// <summary>取得框架服務：<c>ctx.Services.GetRequiredService&lt;INotifier&gt;()</c>、<c>IWorkflowService</c>、<c>MarkKeDbContext</c>…</summary>
    public IServiceProvider Services { get; init; } = null!;
    /// <summary>主表儲存時一併送來的明細（代碼 → 列）；可修改。</summary>
    public Dictionary<string, List<Dictionary<string, object?>>> Details { get; init; } = new();
}

/// <summary>
/// 表單的自訂邏輯。在擴充模組實作並註冊：<c>services.AddSingleton&lt;IDynamicHook, MyHook&gt;()</c>，用 <see cref="FormCode"/> 對應表單。
/// 要擋下操作就丟 <c>ServiceException("訊息")</c>。繼承 <see cref="DynamicHookBase"/> 只需覆寫要用的。
/// </summary>
public interface IDynamicHook
{
    string FormCode { get; }
    IReadOnlyList<DynamicAction> Actions { get; }
    Task BeforeSaveAsync(DynamicContext ctx, CancellationToken ct);
    Task AfterSaveAsync(DynamicContext ctx, CancellationToken ct);
    Task BeforeDeleteAsync(DynamicContext ctx, CancellationToken ct);
    Task AfterDeleteAsync(DynamicContext ctx, CancellationToken ct);
    /// <summary>綁定的簽核流程結束後（<paramref name="result"/>：approved／rejected／withdrawn）。</summary>
    Task AfterWorkflowAsync(DynamicContext ctx, string result, CancellationToken ct);
    /// <summary>執行自訂按鈕。回傳值（可為 null）會原樣回給前端。</summary>
    Task<object?> ExecuteActionAsync(string key, DynamicContext ctx, CancellationToken ct);
}

public abstract class DynamicHookBase : IDynamicHook
{
    public abstract string FormCode { get; }
    public virtual IReadOnlyList<DynamicAction> Actions => Array.Empty<DynamicAction>();
    public virtual Task BeforeSaveAsync(DynamicContext ctx, CancellationToken ct) => Task.CompletedTask;
    public virtual Task AfterSaveAsync(DynamicContext ctx, CancellationToken ct) => Task.CompletedTask;
    public virtual Task BeforeDeleteAsync(DynamicContext ctx, CancellationToken ct) => Task.CompletedTask;
    public virtual Task AfterDeleteAsync(DynamicContext ctx, CancellationToken ct) => Task.CompletedTask;
    public virtual Task AfterWorkflowAsync(DynamicContext ctx, string result, CancellationToken ct) => Task.CompletedTask;
    public virtual Task<object?> ExecuteActionAsync(string key, DynamicContext ctx, CancellationToken ct) => Task.FromResult<object?>(null);
}
