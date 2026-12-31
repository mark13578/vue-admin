using System.Text.Json;
using Microsoft.Extensions.FileProviders;
using System.Text.Json.Serialization;
using MarkKe.Admin.Monitoring;
using MarkKe.Data;
using MarkKe.Framework.Extensions;
using MarkKe.Framework;
using MarkKe.Framework.Middleware;
using MarkKe.Framework.Security;
using MarkKe.Framework.Services;
using MarkKe.Generator;
using MarkKe.Quartz;
using MarkKe.System;

var builder = WebApplication.CreateBuilder(args);

// 安裝程式把本機設定（連接埠、資料庫位置、JWT 密鑰、憑證…）寫在這個檔案，升級時不會被覆蓋；不存在就略過。
// 放在最後載入，優先於 appsettings.json／appsettings.<環境>.json，但仍可被環境變數與命令列覆寫。
builder.Configuration.AddJsonFile(Path.Combine(AppContext.BaseDirectory, "appsettings.Local.json"), optional: true, reloadOnChange: false);
builder.Configuration.AddEnvironmentVariables();
builder.Configuration.AddCommandLine(args);

// 以 Windows 服務執行時（sc create …）向服務管理員回報狀態並把工作目錄設為程式所在資料夾；一般執行時沒有作用
builder.Host.UseWindowsService(o => o.ServiceName = "MarkKeAdmin");

builder.Services.AddMarkKeDatabase(builder.Configuration);
builder.Services.AddMarkKeFramework(builder.Configuration);
builder.Services.AddMarkKeSystem();
builder.Services.AddMarkKeQuartz();
builder.Services.AddMarkKeGenerator();

// 擴充模組：自動載入 Extensions 資料夾裡的 .dll（見 docs/extensions.md）
var extensions = ExtensionLoader.Load(builder.Configuration, Console.WriteLine);
// 內建模組（與擴充模組走同一套機制，不需要放 .dll）
extensions.Insert(0, ExtensionLoader.BuiltIn(new MarkKe.Notify.NotifyModule()));
extensions.Insert(1, ExtensionLoader.BuiltIn(new MarkKe.Workflow.WorkflowModule()));
extensions.Insert(2, ExtensionLoader.BuiltIn(new MarkKe.Storage.StorageModule()));
extensions.Insert(3, ExtensionLoader.BuiltIn(new MarkKe.Dynamic.DynamicModule()));
builder.Services.AddSingleton<IReadOnlyList<ExtensionInfo>>(extensions);

// 反向代理（Nginx、負載平衡器）後面時，用轉送標頭還原使用者的真實 IP 與 https；
// 只信任 ForwardedHeaders:KnownProxies 列出的代理位址（沒設定就只信任本機），否則任何人都能偽造 X-Forwarded-For。
var forwardedEnabled = builder.Configuration.GetValue<bool>("ForwardedHeaders:Enabled");
if (forwardedEnabled)
    builder.Services.Configure<Microsoft.AspNetCore.Builder.ForwardedHeadersOptions>(o =>
    {
        o.ForwardedHeaders = Microsoft.AspNetCore.HttpOverrides.ForwardedHeaders.XForwardedFor | Microsoft.AspNetCore.HttpOverrides.ForwardedHeaders.XForwardedProto;
        foreach (var ip in builder.Configuration.GetSection("ForwardedHeaders:KnownProxies").Get<string[]>() ?? [])
            if (global::System.Net.IPAddress.TryParse(ip, out var addr)) o.KnownProxies.Add(addr);
    });

var mvc = builder.Services.AddControllers();
foreach (var ext in extensions.Where(e => e.Instance is not null))
{
    try
    {
        ext.Instance!.ConfigureServices(builder.Services, builder.Configuration);
        mvc.AddApplicationPart(ext.Assembly!);
    }
    catch (Exception ex) { ext.Error = "ConfigureServices 失敗：" + ex.Message; Console.WriteLine($"擴充模組 {ext.Name} 註冊失敗：{ex.Message}"); }
}
mvc
    .AddJsonOptions(opts =>
    {
        opts.JsonSerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
        opts.JsonSerializerOptions.DictionaryKeyPolicy = JsonNamingPolicy.CamelCase;
        opts.JsonSerializerOptions.DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull;
    });

builder.Services.AddHealthChecks()
    .AddCheck<DatabaseHealthCheck>("database")
    .AddCheck<CacheHealthCheck>("cache");

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

var app = builder.Build();

// 自動建表與 Seed 模式（或透過命令列 --seed 僅執行建表與匯入初始資料後結束）
bool seedOnly = args.Contains("--seed", StringComparer.OrdinalIgnoreCase);
bool autoMigrate = seedOnly || app.Configuration.GetValue("Database:AutoMigrate", true);
bool autoSeed = seedOnly || app.Configuration.GetValue("Database:AutoSeed", true);

if (autoMigrate || autoSeed)
{
    using var scope = app.Services.CreateScope();
    var db = scope.ServiceProvider.GetRequiredService<MarkKeDbContext>();
    await DatabaseSeeder.InitializeAsync(db, autoMigrate, autoSeed);
    foreach (var ext in extensions.Where(e => e.Instance is not null && e.Error is null))
    {
        try
        {
            using var extScope = app.Services.CreateScope();
            await ext.Instance!.InitializeAsync(extScope.ServiceProvider, CancellationToken.None);
        }
        catch (Exception ex) { ext.Error = "InitializeAsync 失敗：" + ex.Message; Console.WriteLine($"擴充模組 {ext.Name} 初始化失敗：{ex.Message}"); }
    }
    if (seedOnly)
    {
        Console.WriteLine("資料庫結構建立與台灣繁體中文初始資料匯入完成。");
        return;
    }
}

// 租戶專屬資料庫：載入各租戶的連線；版本升級時替它們補表補欄位（某個租戶失敗只記錄，不影響其他租戶）
if (app.Configuration.GetValue("Tenant:Enabled", false))
{
    var tenantDbs = app.Services.GetRequiredService<TenantDatabaseService>();
    try
    {
        await tenantDbs.LoadAsync();
        if (!seedOnly && autoMigrate && app.Configuration.GetValue("Tenant:UpgradeOnStartup", true)) await tenantDbs.UpgradeAllAsync();
    }
    catch (Exception ex) { Console.WriteLine("載入租戶專屬資料庫設定失敗：" + ex.Message); }
}

// 設為 Redis 卻連不上時，啟動即失敗並給明確訊息（--seed 只建表的模式不需要快取，略過）
if (!seedOnly) await CachePing.VerifyAtStartupAsync(app.Services, app.Configuration);

// 前端網頁與 API 同站台、同連接埠：安裝包把前端放在 wwwroot，後端直接提供。
// 前端在正式環境以 /prod-api 為 API 前綴（ui/.env.production），所以這裡接受這個前綴；沒有前綴的路徑仍可用。
// 沒有 wwwroot/index.html（開發、測試）時完全不啟用，行為不變。
var frontendIndex = app.Environment.WebRootPath is { Length: > 0 } webRoot ? Path.Combine(webRoot, "index.html") : null;
var hostFrontend = frontendIndex is not null && File.Exists(frontendIndex);
if (hostFrontend) app.UsePathBase("/prod-api");
if (forwardedEnabled) app.UseForwardedHeaders();

app.UseSwagger();
// 前端「系統介面」頁嵌入 /swagger-ui/index.html；使用相對路徑讓經由 /dev-api 代理時也能取得 swagger.json
app.UseSwaggerUI(c =>
{
    c.RoutePrefix = "swagger-ui";
    c.SwaggerEndpoint("../swagger/v1/swagger.json", "MarkKe API");
});

// 上傳檔案（頭像）靜態資源：/profile/** 對應 <ContentRoot>/uploads/**
var uploadsRoot = app.Configuration["Upload:Root"] is { Length: > 0 } up ? Path.GetFullPath(up) : Path.Combine(app.Environment.ContentRootPath, "uploads");
Directory.CreateDirectory(uploadsRoot);
app.UseStaticFiles(new StaticFileOptions
{
    FileProvider = new PhysicalFileProvider(uploadsRoot),
    RequestPath = "/profile"
});

if (hostFrontend)
{
    var publicPrefixes = app.Services.GetServices<PublicPathPrefix>().Select(x => x.Prefix).ToArray();
    app.UseDefaultFiles();
    app.UseStaticFiles();

    // 前端是單頁應用，頁面網址（如 /system/user）與 API 路由撞名，所以啟用前端時 API 只開放 /prod-api 前綴；
    // 沒有前綴的網址一律交給前端：重新整理頁面時回傳 index.html，由前端路由處理。
    // 例外：/health（負載平衡器探測）與 /swagger*（文件）維持原本的路徑。找不到的檔案（有副檔名）與帶 /prod-api 前綴卻不存在的 API 維持 404。
    app.Use(async (context, next) =>
    {
        var path = context.Request.Path;
        var isInfra = path.StartsWithSegments("/health") || path.StartsWithSegments("/swagger") || path.StartsWithSegments("/swagger-ui")
                      || publicPrefixes.Any(p => path.StartsWithSegments(p));      // 模組公開的頁面（例如 /blog）不交給前端
        if (context.Request.PathBase.HasValue || isInfra) { await next(); return; }

        if (!HttpMethods.IsGet(context.Request.Method) && !HttpMethods.IsHead(context.Request.Method) || Path.HasExtension(path.Value))
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }
        context.Response.ContentType = "text/html; charset=utf-8";
        await context.Response.Body.WriteAsync(await File.ReadAllBytesAsync(frontendIndex!, context.RequestAborted), context.RequestAborted);
    });
}

app.UseMiddleware<GlobalExceptionMiddleware>();
app.UseCors();
app.UseRouting();
app.UseMiddleware<JwtAuthMiddleware>();
app.UseAuthorization();
app.MapControllers();
// 供負載平衡器／監控系統探測：匿名可存取，只回報狀態，不含例外細節；任一項不健康回 503
app.MapHealthChecks("/health", HealthEndpoint.Options());

app.Run();

public partial class Program { }
