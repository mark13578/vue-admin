using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MarkKe.Data;

namespace MarkKe.Tests;

/// <summary>每個測試類別使用獨立的暫存 SQLite 資料庫，並關閉驗證碼。</summary>
public sealed class ApiFactory : WebApplicationFactory<Program>
{
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"markke-test-{Guid.NewGuid():N}.db");

    public string GeneratorRoot { get; } = Path.Combine(Path.GetTempPath(), $"markke-gen-{Guid.NewGuid():N}");
    private readonly string _uploadDir = Path.Combine(Path.GetTempPath(), $"markke-upload-{Guid.NewGuid():N}");

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.UseSetting("ConnectionStrings:Default", $"Data Source={_dbPath}");
        builder.UseSetting("Upload:Root", _uploadDir);
        builder.UseSetting("Generator:OutputRoot", GeneratorRoot);
        builder.UseSetting("Database:AutoMigrate", "true");
        builder.UseSetting("Database:AutoSeed", "true");
    }

    public async Task<HttpClient> CreateAdminClientAsync()
    {
        var client = CreateClient();
        using (var scope = Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<MarkKeDbContext>();
            await db.SysConfigs.Where(c => c.ConfigKey == "sys.account.captchaEnabled")
                .ExecuteUpdateAsync(s => s.SetProperty(c => c.ConfigValue, "false"));
        }
        var resp = await client.PostAsJsonAsync("/login", new { username = "admin", password = "admin123", code = "", uuid = "" });
        var json = await resp.Content.ReadFromJsonAsync<JsonElement>();
        var token = json.GetProperty("token").GetString();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        try { if (Directory.Exists(_uploadDir)) Directory.Delete(_uploadDir, true); } catch { }
        try { if (Directory.Exists(GeneratorRoot)) Directory.Delete(GeneratorRoot, true); } catch { }
        foreach (var f in new[] { _dbPath, _dbPath + "-wal", _dbPath + "-shm" })
            try { File.Delete(f); } catch { /* 忽略暫存檔清理失敗 */ }
    }
}
