using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using FluentFTP;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using MarkKe.Common.Exceptions;

namespace MarkKe.Blog;

/// <summary>檔案存放位置的設定（每個租戶一份）。機密欄位在 API 回傳時以 ****** 遮蔽。</summary>
public sealed class StorageConfig
{
    public const string Mask = "******";
    /// <summary>local（本機，預設）、ftp、r2（Cloudflare R2）。</summary>
    public string Provider { get; set; } = "local";
    /// <summary>檔案的公開網址前綴（ftp、r2 必填），例如 https://img.example.com 。檔案網址 = 前綴 + / + 相對路徑。</summary>
    public string? PublicBaseUrl { get; set; }

    public string? FtpHost { get; set; }
    public int FtpPort { get; set; } = 21;
    public string? FtpUser { get; set; }
    public string? FtpPassword { get; set; }
    /// <summary>FTP 上的根資料夾，例如 /public_html/blog。</summary>
    public string FtpDir { get; set; } = "/";
    /// <summary>使用 FTPS（明示 TLS）。</summary>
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

/// <summary>檔案儲存：依租戶設定存到本機、FTP 或 Cloudflare R2。</summary>
public class BlogStorageService
{
    private static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true };
    private readonly BlogDbContext _db;
    private readonly IConfiguration _config;
    private readonly IWebHostEnvironment _env;
    private readonly IHttpClientFactory _http;

    public BlogStorageService(BlogDbContext db, IConfiguration config, IWebHostEnvironment env, IHttpClientFactory http)
    { _db = db; _config = config; _env = env; _http = http; }

    public string LocalRoot => BlogFileAdminController.UploadRoot(_config, _env);

    public async Task<StorageConfig> GetConfigAsync()
    {
        var row = await _db.Settings.AsNoTracking().FirstOrDefaultAsync(s => s.Key == "storage");
        if (row is null) return new StorageConfig();
        try { return JsonSerializer.Deserialize<StorageConfig>(row.Value, Json) ?? new StorageConfig(); }
        catch (JsonException) { return new StorageConfig(); }
    }

    public async Task SaveConfigAsync(StorageConfig input, string? by)
    {
        var old = await GetConfigAsync();
        // 機密欄位留空或維持遮蔽 = 沿用原值
        if (string.IsNullOrEmpty(input.FtpPassword) || input.FtpPassword == StorageConfig.Mask) input.FtpPassword = old.FtpPassword;
        if (string.IsNullOrEmpty(input.R2SecretAccessKey) || input.R2SecretAccessKey == StorageConfig.Mask) input.R2SecretAccessKey = old.R2SecretAccessKey;
        Validate(input);
        var row = await _db.Settings.FirstOrDefaultAsync(s => s.Key == "storage");
        var json = JsonSerializer.Serialize(input, Json);
        if (row is null) _db.Settings.Add(new BlogSetting { Key = "storage", Value = json, CreateBy = by });
        else { row.Value = json; row.UpdateBy = by; }
        await _db.SaveChangesAsync();
    }

    public static void Validate(StorageConfig c)
    {
        if (c.Provider is not ("local" or "ftp" or "r2")) throw new ServiceException("儲存位置只能是本機、FTP 或 Cloudflare R2");
        if (c.Provider == "local") return;
        if (!(Uri.TryCreate(c.PublicBaseUrl, UriKind.Absolute, out var u) && u.Scheme is "http" or "https")) throw new ServiceException("請填寫檔案的公開網址前綴（http:// 或 https:// 開頭），沒有它前台看不到檔案");
        if (c.Provider == "ftp")
        {
            if (string.IsNullOrWhiteSpace(c.FtpHost) || string.IsNullOrWhiteSpace(c.FtpUser) || string.IsNullOrEmpty(c.FtpPassword)) throw new ServiceException("FTP 主機、帳號、密碼都必填");
            if (c.FtpPort is < 1 or > 65535) throw new ServiceException("FTP 連接埠不正確");
            if (string.IsNullOrWhiteSpace(c.FtpDir) || !c.FtpDir.StartsWith('/') || c.FtpDir.Contains("..")) throw new ServiceException("FTP 資料夾必須以 / 開頭，且不可包含 ..");
        }
        else if (string.IsNullOrWhiteSpace(c.R2AccountId) || string.IsNullOrWhiteSpace(c.R2AccessKeyId) || string.IsNullOrEmpty(c.R2SecretAccessKey) || string.IsNullOrWhiteSpace(c.R2Bucket))
            throw new ServiceException("R2 的帳號 ID、Access Key ID、Secret、Bucket 都必填");
    }

    /// <summary>儲存檔案，回傳 (儲存位置, 相對路徑, 公開網址)。</summary>
    public async Task<(string Storage, string Key, string Url)> SaveAsync(Stream content, long length, string key, string contentType, CancellationToken ct = default)
    {
        var c = await GetConfigAsync();
        switch (c.Provider)
        {
            case "ftp":
                await using (var ftp = NewFtp(c))
                {
                    await ftp.Connect(ct);
                    var status = await ftp.UploadStream(content, FtpPath(c, key), FtpRemoteExists.Overwrite, createRemoteDir: true, token: ct);
                    if (status == FtpStatus.Failed) throw new ServiceException("FTP 上傳失敗");
                }
                return ("ftp", key, PublicUrl(c, key));
            case "r2":
                var bytes = await ReadAllAsync(content, length, ct);
                using (var res = await R2Request(c, HttpMethod.Put, key, bytes, contentType, ct))
                    if (!res.IsSuccessStatusCode) throw new ServiceException($"R2 上傳失敗（HTTP {(int)res.StatusCode}）：{await Brief(res)}");
                return ("r2", key, PublicUrl(c, key));
            default:
                var full = LocalPath(key);
                Directory.CreateDirectory(Path.GetDirectoryName(full)!);
                await using (var fs = global::System.IO.File.Create(full)) await content.CopyToAsync(fs, ct);
                return ("local", key, "/profile/" + key);
        }
    }

    /// <summary>刪除實體檔案。回傳 false 表示沒有刪成（例如目前設定已不是當初存放的位置）；呼叫端仍可移除資料庫紀錄。</summary>
    public async Task<bool> DeleteAsync(string storage, string? key, CancellationToken ct = default)
    {
        if (string.IsNullOrEmpty(key)) return false;
        var c = await GetConfigAsync();
        try
        {
            switch (storage)
            {
                case "local":
                    var full = LocalPath(key);
                    if (global::System.IO.File.Exists(full)) global::System.IO.File.Delete(full);
                    return true;
                case "ftp" when c.Provider == "ftp":
                    await using (var ftp = NewFtp(c)) { await ftp.Connect(ct); await ftp.DeleteFile(FtpPath(c, key), ct); }
                    return true;
                case "r2" when c.Provider == "r2":
                    using (var res = await R2Request(c, HttpMethod.Delete, key, [], null, ct)) return res.IsSuccessStatusCode;
                default: return false;
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { return false; }
    }

    /// <summary>用目前設定上傳一個小檔再刪除，確認設定可用。</summary>
    public async Task TestAsync(StorageConfig? candidate, CancellationToken ct = default)
    {
        var c = candidate ?? await GetConfigAsync();
        if (candidate is not null)
        {
            var old = await GetConfigAsync();
            if (string.IsNullOrEmpty(c.FtpPassword) || c.FtpPassword == StorageConfig.Mask) c.FtpPassword = old.FtpPassword;
            if (string.IsNullOrEmpty(c.R2SecretAccessKey) || c.R2SecretAccessKey == StorageConfig.Mask) c.R2SecretAccessKey = old.R2SecretAccessKey;
        }
        Validate(c);
        if (c.Provider == "local") return;
        var key = $"blog/_test/{Guid.NewGuid():N}.txt";
        var data = Encoding.UTF8.GetBytes("markke storage test");
        if (c.Provider == "ftp")
        {
            await using var ftp = NewFtp(c);
            await ftp.Connect(ct);
            using var ms = new MemoryStream(data);
            if (await ftp.UploadStream(ms, FtpPath(c, key), FtpRemoteExists.Overwrite, createRemoteDir: true, token: ct) == FtpStatus.Failed) throw new ServiceException("FTP 上傳失敗");
            await ftp.DeleteFile(FtpPath(c, key), ct);
        }
        else
        {
            using (var put = await R2Request(c, HttpMethod.Put, key, data, "text/plain", ct))
                if (!put.IsSuccessStatusCode) throw new ServiceException($"R2 測試失敗（HTTP {(int)put.StatusCode}）：{await Brief(put)}");
            using var del = await R2Request(c, HttpMethod.Delete, key, [], null, ct);
        }
    }

    // ---------------------------------------------------------------- 本機
    private string LocalPath(string key)
    {
        var root = Path.GetFullPath(LocalRoot);
        var full = Path.GetFullPath(Path.Combine(root, key.Replace('/', Path.DirectorySeparatorChar)));
        if (!full.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) throw new ServiceException("路徑不正確");
        return full;
    }

    // ---------------------------------------------------------------- FTP
    private static AsyncFtpClient NewFtp(StorageConfig c)
    {
        var client = new AsyncFtpClient(c.FtpHost!, c.FtpUser!, c.FtpPassword!, c.FtpPort);
        client.Config.EncryptionMode = c.FtpTls ? FtpEncryptionMode.Explicit : FtpEncryptionMode.None;
        client.Config.ConnectTimeout = 10000;
        client.Config.ReadTimeout = 30000;
        client.Config.DataConnectionConnectTimeout = 10000;
        return client;
    }

    private static string FtpPath(StorageConfig c, string key) => c.FtpDir.TrimEnd('/') + "/" + key;
    private static string PublicUrl(StorageConfig c, string key) => c.PublicBaseUrl!.TrimEnd('/') + "/" + key;

    // ---------------------------------------------------------------- Cloudflare R2（S3 相容 API，簽章 v4）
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
        if (method == HttpMethod.Put)
        {
            req.Content = new ByteArrayContent(body);
            if (!string.IsNullOrEmpty(contentType)) req.Content.Headers.TryAddWithoutValidation("Content-Type", contentType);
        }
        return await _http.CreateClient("blog-r2").SendAsync(req, ct);
    }

    private static async Task<string> Brief(HttpResponseMessage res)
    {
        var s = await res.Content.ReadAsStringAsync();
        return s.Length > 200 ? s[..200] : s;
    }

    private static async Task<byte[]> ReadAllAsync(Stream s, long length, CancellationToken ct)
    {
        using var ms = new MemoryStream(length is > 0 and < int.MaxValue ? (int)length : 0);
        await s.CopyToAsync(ms, ct);
        return ms.ToArray();
    }
}
