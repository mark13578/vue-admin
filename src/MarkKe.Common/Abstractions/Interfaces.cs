namespace MarkKe.Common.Abstractions;

/// <summary>
/// 統一快取介面（可切換 MemoryCache 或 Redis）
/// </summary>
public interface ICacheService
{
    Task<T?> GetAsync<T>(string key, CancellationToken ct = default);
    Task SetAsync<T>(string key, T value, TimeSpan? expiry = null, CancellationToken ct = default);
    Task RemoveAsync(string key, CancellationToken ct = default);
    Task RemoveByPrefixAsync(string prefix, CancellationToken ct = default);
    Task<IReadOnlyList<string>> GetKeysAsync(string pattern = "*", CancellationToken ct = default);
    Task<bool> ExistsAsync(string key, CancellationToken ct = default);

    /// <summary>快取狀態（供「快取監控」頁顯示）。Redis 回傳 INFO 內容；記憶體快取回傳等價的程序內資訊。</summary>
    Task<CacheInfo> GetInfoAsync(CancellationToken ct = default);
}

/// <param name="Info">欄位名稱沿用 Redis INFO（redis_version、used_memory_human…），前端直接顯示。</param>
/// <param name="DbSize">目前的 key 數量。</param>
/// <param name="CommandStats">各指令呼叫次數（Redis 的 commandstats；記憶體快取為空）。</param>
public record CacheInfo(IReadOnlyDictionary<string, string> Info, long DbSize, IReadOnlyList<CacheCommandStat> CommandStats);

public record CacheCommandStat(string Name, long Value);

/// <summary>
/// 外部身分驗證擴充介面（預留給未來串接 DC / Active Directory / RADIUS）
/// </summary>
public interface IAuthProvider
{
    string ProviderName { get; }
    Task<ExternalAuthResult> AuthenticateAsync(string username, string password, CancellationToken ct = default);
}

public record ExternalAuthResult(
    bool Succeeded,
    string? ExternalId = null,
    string? DisplayName = null,
    string? Email = null,
    string? ErrorMessage = null);

/// <summary>
/// AI 對話擴充介面（預留給未來串接 Gemini API / Anthropic Claude API）
/// </summary>
public interface IAiChatService
{
    string ProviderName { get; }
    Task<string> CompleteAsync(string systemPrompt, string userPrompt, CancellationToken ct = default);
    IAsyncEnumerable<string> StreamAsync(string systemPrompt, string userPrompt, CancellationToken ct = default);
}
