namespace MarkKe.Framework.Extensions;

/// <summary>
/// 刪除租戶時，核心只清自己的資料表。模組與擴充有自己的資料時，註冊這個介面
/// （<c>services.AddScoped&lt;ITenantDataCleaner, MyCleaner&gt;()</c>），刪除租戶就會一併呼叫，把該租戶的資料清掉。
/// </summary>
public interface ITenantDataCleaner
{
    Task DeleteTenantDataAsync(long tenantId, CancellationToken cancellationToken = default);
}
