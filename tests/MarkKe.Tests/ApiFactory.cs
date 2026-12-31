using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MarkKe.Data;

namespace MarkKe.Tests;

/// <summary>每個測試類別使用獨立的暫存資料庫（預設 SQLite，可用環境變數改成其他資料庫，見 <see cref="TestDatabase"/>），並關閉驗證碼。</summary>
public sealed class ApiFactory : WebApplicationFactory<Program>
{
    private readonly TestDatabase _database = TestDatabase.Create();

    public string GeneratorRoot { get; } = Path.Combine(Path.GetTempPath(), $"markke-gen-{Guid.NewGuid():N}");
    private readonly string _uploadDir = Path.Combine(Path.GetTempPath(), $"markke-upload-{Guid.NewGuid():N}");

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.UseSetting("Tenant:Enabled", "false");     // 預設的測試基準是單租戶；多租戶的測試類別自己改成 true
        builder.UseSetting("Database:Provider", _database.ProviderName);
        builder.UseSetting("ConnectionStrings:Default", _database.ConnectionString);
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
        }
        await PolicyTestHelper.SetAsync(Services, p => p.CaptchaEnabled = false);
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
        _database.Dispose();
    }
}


/// <summary>測試用：直接改某個租戶的登入原則（不經過 API）。</summary>
public static class PolicyTestHelper
{
    public static async Task SetAsync(IServiceProvider sp, Action<MarkKe.Common.Abstractions.LoginPolicy> change, string? tenantCode = null)
    {
        using var scope = sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<MarkKeDbContext>();
        var code = string.IsNullOrWhiteSpace(tenantCode) ? MarkKe.Common.Abstractions.TenantConstants.DefaultTenantCode : tenantCode.Trim().ToLowerInvariant();
        var tenantId = await db.SysTenants.Where(t => t.TenantCode == code).Select(t => t.TenantId).SingleAsync();
        if (scope.ServiceProvider.GetRequiredService<MarkKe.Common.Abstractions.ITenantContext>() is MarkKe.Common.Abstractions.TenantContext tc) tc.Use(tenantId);   // 以該租戶的身分寫入
        var row = await db.SysLoginPolicies.IgnoreQueryFilters().Where(p => p.TenantId == tenantId).FirstOrDefaultAsync();
        var policy = MarkKe.Common.Abstractions.LoginPolicy.FromJson(row?.PolicyJson);
        change(policy);
        if (row is null) db.SysLoginPolicies.Add(new MarkKe.Data.Entities.SysLoginPolicy { TenantId = tenantId, PolicyJson = policy.ToJson() });
        else row.PolicyJson = policy.ToJson();
        await db.SaveChangesAsync();
    }

    /// <summary>把整份原則換成指定內容（逐一複製屬性）。</summary>
    public static Task ReplaceAsync(IServiceProvider sp, MarkKe.Common.Abstractions.LoginPolicy replacement, string? tenantCode = null)
        => SetAsync(sp, p =>
        {
            foreach (var prop in typeof(MarkKe.Common.Abstractions.LoginPolicy).GetProperties().Where(x => x.CanWrite))
                prop.SetValue(p, prop.GetValue(replacement));
        }, tenantCode);
}
