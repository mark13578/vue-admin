using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using FluentFTP;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using MarkKe.Common.Exceptions;
using MarkKe.Framework.Security;

namespace MarkKe.Storage;

/// <summary>檔案存放設定（每個租戶一份）。機密欄位在 API 回傳時以 ****** 遮蔽。</summary>
public sealed class StorageConfig
{
    public const string Mask = "******";
    /// <summary>local（本機或網路路徑）、ftp、r2（Cloudflare R2）。</summary>
    public string Provider { get; set; } = "local";
    /// <summary>local 的根資料夾；留空用預設的 uploads。可填網路路徑，例如 <c>\\fileserver\markke</c>（執行網站的帳號要有讀寫權限）。</summary>
    public string? LocalDir { get; set; }
    /// <summary>單一檔案大小上限（MB）。</summary>
    public int MaxSizeMb { get; set; } = 50;

    public string? FtpHost { get; set; }
    public int FtpPort { get; set; } = 21;
    public string? FtpUser { get; set; }
    public string? FtpPassword { get; set; }
    public string FtpDir { get; set; } = "/";
    public bool FtpTls { get; set; } = true;

    public string? R2AccountId { get; set; }
    public string? R2AccessKeyId { get; set; }
    public string? R2SecretAccessKey { get; set; }
    public string? R2Bucket { get; set; }

    public StorageConfig Masked()
    {
        var c = (StorageConfig)MemberwiseClone();
        if (!string.IsNullOrEmpty(c.FtpPassword)) c.FtpPassword = Mask;
        if (!string.IsNullOrEmpty(c.R2SecretAccessKey)) c.R2SecretAccessKey = Mask;
        return c;
    }
}

/// <summary>各模組實作，決定誰能上傳、誰能讀某個範圍（<see cref="FileObject.Scope"/>）的檔案。</summary>
public interface IFileAccessPolicy
{
    /// <summary>負責的範圍前綴，例如 <c>dyn:</c>。</summary>
    string ScopePrefix { get; }
    Task<bool> CanUploadAsync(string scope, LoginUser user, CancellationToken ct);
    Task<bool> CanReadAsync(FileObject file, LoginUser user, CancellationToken ct);
}

/// <summary>共用檔案儲存：依租戶設定存到本機（含網路路徑）、FTP 或 Cloudflare R2。檔案一律不公開，由 API 驗證後讀取。</summary>
public class StorageService
{
    private static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true };
    private static readonly string[] Blocked = [".exe", ".bat", ".cmd", ".com", ".msi", ".ps1", ".vbs", ".vbe", ".js", ".jse", ".wsf", ".scr", ".dll", ".sh", ".jar", ".html", ".htm", ".hta", ".svg", ".php", ".aspx", ".cshtml"];
    private readonly StorageDbContext _db;
    private readonly IConfiguration _config;
    private readonly IWebHostEnvironment _env;
    private readonly IHttpClientFactory _http;

    public StorageService(StorageDbContext db, IConfiguration config, IWebHostEnvironment env, IHttpClientFactory http) { _db = db; _config = config; _env = env; _http = http; }

    public string DefaultLocalRoot => _config["Upload:Root"] is { Length: > 0 } up ? Path.GetFullPath(up) : Path.Combine(_env.ContentRootPath, "uploads");

    // ---------------------------------------------------------------- 設定
    public async Task<StorageConfig> GetConfigAsync(CancellationToken ct = default)
    {
        var row = await _db.Settings.AsNoTracking().FirstOrDefaultAsync(ct);
        if (row is null) return new StorageConfig();
        try { return JsonSerializer.Deserialize<StorageConfig>(row.ConfigJson, Json) ?? new StorageConfig(); } catch (JsonException) { return new StorageConfig(); }
    }

    private static void KeepSecrets(StorageConfig input, StorageConfig old)
    {
        if (string.IsNullOrEmpty(input.FtpPassword) || input.FtpPassword == StorageConfig.Mask) input.FtpPassword = old.FtpPassword;
        if (string.IsNullOrEmpty(input.R2SecretAccessKey) || input.R2SecretAccessKey == StorageConfig.Mask) input.R2SecretAccessKey = old.R2SecretAccessKey;
    }

    public async Task SaveConfigAsync(StorageConfig input, string? by, CancellationToken ct = default)
    {
        KeepSecrets(input, await GetConfigAsync(ct));
        Validate(input);
        var row = await _db.Settings.FirstOrDefaultAsync(ct);
        var json = JsonSerializer.Serialize(input, Json);
        if (row is null) _db.Settings.Add(new StorageSetting { ConfigJson = json, UpdateBy = by, UpdateTime = DateTime.UtcNow });
        else { row.ConfigJson = json; row.UpdateBy = by; row.UpdateTime = DateTime.UtcNow; }
        await _db.SaveChangesAsync(ct);
    }

    public static void Validate(StorageConfig c)
    {
        if (c.Provider is not ("local" or "ftp" or "r2")) throw new ServiceException("儲存位置只能是本機（含網路路徑）、FTP 或 Cloudflare R2");
        if (c.MaxSizeMb is < 1 or > 500) throw new ServiceException("檔案大小上限要在 1 到 500 MB 之間");
        if (c.Provider == "local") { if (!string.IsNullOrWhiteSpace(c.LocalDir) && c.LocalDir.Contains("..")) throw new ServiceException("資料夾路徑不可包含 .."); return; }
        if (c.Provider == "ftp")
        {
            if (string.IsNullOrWhiteSpace(c.FtpHost) || string.IsNullOrWhiteSpace(c.FtpUser) || string.IsNullOrEmpty(c.FtpPassword)) throw new ServiceException("FTP 主機、帳號、密碼都必填");
            if (c.FtpPort is < 1 or > 65535) throw new ServiceException("FTP 連接埠不正確");
            if (string.IsNullOrWhiteSpace(c.FtpDir) || !c.FtpDir.StartsWith('/') || c.FtpDir.Contains("..")) throw new ServiceException("FTP 資料夾必須以 / 開頭，且不可包含 ..");
        }
        else if (string.IsNullOrWhiteSpace(c.R2AccountId) || string.IsNullOrWhiteSpace(c.R2AccessKeyId) || string.IsNullOrEmpty(c.R2SecretAccessKey) || string.IsNullOrWhiteSpace(c.R2Bucket))
            throw new ServiceException("R2 的帳號 ID、Access Key ID、Secret、Bucket 都必填");
    }

    /// <summary>用候選設定（或目前設定）寫入、讀回、刪除一個小檔，確認真的可用。</summary>
    public async Task TestAsync(StorageConfig? candidate, CancellationToken ct = default)
    {
        var c = candidate ?? await GetConfigAsync(ct);
        if (candidate is not null) KeepSecrets(c, await GetConfigAsync(ct));
        Validate(c);
        var key = $"attach/_test/{Guid.NewGuid():N}.txt";
        var data = Encoding.UTF8.GetBytes("markke storage test");
        await PutAsync(c, key, new MemoryStream(data), data.Length, "text/plain", ct);
        using var back = await GetAsync(c, key, ct);
        if (back.Length != data.Length) throw new ServiceException("讀回的檔案大小不一致");
        await RemoveAsync(c, key, ct);
    }

    // ---------------------------------------------------------------- 檔案
    private static string Slug(string s) => new(s.Select(ch => char.IsLetterOrDigit(ch) || ch is '_' or '-' ? ch : '_').ToArray());

    public static void CheckName(string name)
    {
        var ext = Path.GetExtension(name).ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(name) || name.Length > 255) throw new ServiceException("檔名不正確");
        if (Blocked.Contains(ext)) throw new ServiceException($"不允許上傳「{ext}」檔案");
    }

    /// <summary>上傳一個檔案（暫存狀態，尚未綁定資料）。</summary>
    public async Task<FileObject> UploadAsync(Stream content, long length, string fileName, string? contentType, string scope, LoginUser? user, CancellationToken ct = default)
    {
        var c = await GetConfigAsync(ct);
        fileName = Path.GetFileName(fileName.Replace('\\', '/'));
        CheckName(fileName);
        if (length > c.MaxSizeMb * 1024L * 1024) throw new ServiceException($"檔案超過 {c.MaxSizeMb} MB 的上限");
        if (length == 0) throw new ServiceException("檔案是空的");
        await CleanupAsync(ct);

        var tenant = _db.CurrentTenantId;
        var key = $"attach/t{tenant}/{Slug(scope)}/{DateTime.UtcNow:yyyyMM}/{Guid.NewGuid():N}{Path.GetExtension(fileName).ToLowerInvariant()}";
        await using var buffer = new MemoryStream(length is > 0 and < int.MaxValue ? (int)length : 0);
        await content.CopyToAsync(buffer, ct);
        if (buffer.Length > c.MaxSizeMb * 1024L * 1024) throw new ServiceException($"檔案超過 {c.MaxSizeMb} MB 的上限");
        var hash = Convert.ToHexString(SHA256.HashData(buffer.ToArray())).ToLowerInvariant();
        buffer.Position = 0;
        await PutAsync(c, key, buffer, buffer.Length, contentType, ct);

        var f = new FileObject { Scope = scope, FileName = fileName, Storage = c.Provider, StorageKey = key, Size = buffer.Length, ContentType = contentType, Sha256 = hash, UploaderId = user?.UserId, Uploader = user?.User.UserName };
        _db.Files.Add(f);
        await _db.SaveChangesAsync(ct);
        return f;
    }

    public Task<FileObject?> FindAsync(long id, CancellationToken ct = default) => _db.Files.AsNoTracking().FirstOrDefaultAsync(f => f.FileId == id, ct);
    public Task<List<FileObject>> FindAsync(IReadOnlyCollection<long> ids, CancellationToken ct = default) => _db.Files.AsNoTracking().Where(f => ids.Contains(f.FileId)).ToListAsync(ct);

    /// <summary>讀取檔案內容（位置依檔案當初存放的設定；若設定已換掉，仍用目前設定嘗試讀取同一種儲存位置）。</summary>
    public async Task<Stream> OpenAsync(FileObject f, CancellationToken ct = default)
    {
        var c = await GetConfigAsync(ct);
        if (c.Provider != f.Storage) throw new ServiceException($"這個檔案存放在「{f.Storage}」，但目前儲存設定是「{c.Provider}」，請暫時改回原設定才能下載");
        return await GetAsync(c, f.StorageKey, ct);
    }

    /// <summary>把暫存檔綁到資料上（或換綁）。</summary>
    public async Task BindAsync(IReadOnlyCollection<long> ids, string scope, long refId, string field, CancellationToken ct = default)
    {
        if (ids.Count == 0) return;
        foreach (var f in await _db.Files.Where(x => ids.Contains(x.FileId) && x.Scope == scope).ToListAsync(ct)) { f.RefId = refId; f.RefField = field; }
        await _db.SaveChangesAsync(ct);
    }

    /// <summary>刪除檔案（實體檔案與記錄）。</summary>
    public async Task DeleteAsync(IReadOnlyCollection<long> ids, CancellationToken ct = default)
    {
        if (ids.Count == 0) return;
        var c = await GetConfigAsync(ct);
        var rows = await _db.Files.Where(f => ids.Contains(f.FileId)).ToListAsync(ct);
        foreach (var f in rows) { await TryRemove(c, f, ct); }
        _db.Files.RemoveRange(rows);
        await _db.SaveChangesAsync(ct);
    }

    private async Task TryRemove(StorageConfig c, FileObject f, CancellationToken ct)
    {
        if (f.Storage != c.Provider) return;                              // 設定已換掉：留著實體檔，避免誤刪
        try { await RemoveAsync(c, f.StorageKey, ct); } catch (Exception ex) when (ex is not OperationCanceledException) { /* 實體檔案刪不掉不阻擋刪除記錄 */ }
    }

    /// <summary>清掉超過一天還沒綁定資料的暫存檔。</summary>
    public async Task CleanupAsync(CancellationToken ct = default)
    {
        var limit = DateTime.UtcNow.AddDays(-1);
        var old = await _db.Files.Where(f => f.RefId == null && f.CreateTime < limit).Take(50).ToListAsync(ct);
        if (old.Count == 0) return;
        var c = await GetConfigAsync(ct);
        foreach (var f in old) await TryRemove(c, f, ct);
        _db.Files.RemoveRange(old);
        await _db.SaveChangesAsync(ct);
    }

    /// <summary>刪除這個租戶的所有檔案（刪除租戶時）。</summary>
    public async Task DeleteTenantFilesAsync(CancellationToken ct = default)
    {
        var c = await GetConfigAsync(ct);
        foreach (var f in await _db.Files.ToListAsync(ct)) await TryRemove(c, f, ct);
        _db.Files.RemoveRange(await _db.Files.ToListAsync(ct));
        _db.Settings.RemoveRange(await _db.Settings.ToListAsync(ct));
        await _db.SaveChangesAsync(ct);
    }

    // ---------------------------------------------------------------- 各儲存位置
    private async Task PutAsync(StorageConfig c, string key, Stream content, long length, string? contentType, CancellationToken ct)
    {
        switch (c.Provider)
        {
            case "ftp":
                await using (var ftp = NewFtp(c))
                {
                    await ftp.Connect(ct);
                    if (await ftp.UploadStream(content, FtpPath(c, key), FtpRemoteExists.Overwrite, createRemoteDir: true, token: ct) == FtpStatus.Failed) throw new ServiceException("FTP 上傳失敗");
                }
                break;
            case "r2":
                using (var ms = new MemoryStream()) { await content.CopyToAsync(ms, ct); using var res = await R2Request(c, HttpMethod.Put, key, ms.ToArray(), contentType, ct); if (!res.IsSuccessStatusCode) throw new ServiceException($"R2 上傳失敗（HTTP {(int)res.StatusCode}）：{await Brief(res)}"); }
                break;
            default:
                var full = LocalPath(c, key);
                try { Directory.CreateDirectory(Path.GetDirectoryName(full)!); await using var fs = global::System.IO.File.Create(full); await content.CopyToAsync(fs, ct); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { throw new ServiceException("無法寫入檔案資料夾：" + ex.Message); }
                break;
        }
    }

    private async Task<MemoryStream> GetAsync(StorageConfig c, string key, CancellationToken ct)
    {
        var ms = new MemoryStream();
        switch (c.Provider)
        {
            case "ftp":
                await using (var ftp = NewFtp(c)) { await ftp.Connect(ct); if (!await ftp.DownloadStream(ms, FtpPath(c, key), token: ct)) throw new ServiceException("FTP 讀取失敗，檔案可能已不存在"); }
                break;
            case "r2":
                using (var res = await R2Request(c, HttpMethod.Get, key, [], null, ct)) { if (!res.IsSuccessStatusCode) throw new ServiceException($"R2 讀取失敗（HTTP {(int)res.StatusCode}）"); await res.Content.CopyToAsync(ms, ct); }
                break;
            default:
                var full = LocalPath(c, key);
                if (!global::System.IO.File.Exists(full)) throw new ServiceException("檔案不存在或已被移除");
                await using (var fs = global::System.IO.File.OpenRead(full)) await fs.CopyToAsync(ms, ct);
                break;
        }
        ms.Position = 0;
        return ms;
    }

    private async Task RemoveAsync(StorageConfig c, string key, CancellationToken ct)
    {
        switch (c.Provider)
        {
            case "ftp": await using (var ftp = NewFtp(c)) { await ftp.Connect(ct); await ftp.DeleteFile(FtpPath(c, key), ct); } break;
            case "r2": using (await R2Request(c, HttpMethod.Delete, key, [], null, ct)) { } break;
            default: var full = LocalPath(c, key); if (global::System.IO.File.Exists(full)) global::System.IO.File.Delete(full); break;
        }
    }

    private string LocalPath(StorageConfig c, string key)
    {
        var root = Path.GetFullPath(string.IsNullOrWhiteSpace(c.LocalDir) ? DefaultLocalRoot : c.LocalDir!);
        var full = Path.GetFullPath(Path.Combine(root, key.Replace('/', Path.DirectorySeparatorChar)));
        if (!full.StartsWith(root.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) throw new ServiceException("路徑不正確");
        return full;
    }

    private static AsyncFtpClient NewFtp(StorageConfig c)
    {
        var client = new AsyncFtpClient(c.FtpHost!, c.FtpUser!, c.FtpPassword!, c.FtpPort);
        client.Config.EncryptionMode = c.FtpTls ? FtpEncryptionMode.Explicit : FtpEncryptionMode.None;
        client.Config.ConnectTimeout = 10000; client.Config.ReadTimeout = 30000; client.Config.DataConnectionConnectTimeout = 10000;
        return client;
    }
    private static string FtpPath(StorageConfig c, string key) => c.FtpDir.TrimEnd('/') + "/" + key;

    private async Task<HttpResponseMessage> R2Request(StorageConfig c, HttpMethod method, string key, byte[] body, string? contentType, CancellationToken ct)
    {
        var host = $"{c.R2AccountId!.Trim()}.r2.cloudflarestorage.com";
        var path = "/" + Uri.EscapeDataString(c.R2Bucket!.Trim()) + "/" + string.Join('/', key.Split('/').Select(Uri.EscapeDataString));
        var hash = SigV4.Hex(SHA256.HashData(body));
        var now = DateTime.UtcNow;
        var headers = new SortedDictionary<string, string>(StringComparer.Ordinal) { ["host"] = host, ["x-amz-content-sha256"] = hash, ["x-amz-date"] = now.ToString("yyyyMMdd'T'HHmmss'Z'") };
        var auth = SigV4.Authorization(method.Method, path, headers, hash, c.R2AccessKeyId!.Trim(), c.R2SecretAccessKey!, "auto", "s3", now);
        var req = new HttpRequestMessage(method, $"https://{host}{path}");
        req.Headers.TryAddWithoutValidation("x-amz-content-sha256", hash);
        req.Headers.TryAddWithoutValidation("x-amz-date", headers["x-amz-date"]);
        req.Headers.TryAddWithoutValidation("Authorization", auth);
        if (method == HttpMethod.Put) { req.Content = new ByteArrayContent(body); if (!string.IsNullOrEmpty(contentType)) req.Content.Headers.TryAddWithoutValidation("Content-Type", contentType); }
        return await _http.CreateClient("storage-r2").SendAsync(req, ct);
    }

    private static async Task<string> Brief(HttpResponseMessage res) { var s = await res.Content.ReadAsStringAsync(); return s.Length > 200 ? s[..200] : s; }
}
