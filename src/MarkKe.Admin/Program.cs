using System.Text.Json;
using Microsoft.Extensions.FileProviders;
using System.Text.Json.Serialization;
using MarkKe.Admin.Monitoring;
using MarkKe.Data;
using MarkKe.Framework;
using MarkKe.Framework.Middleware;
using MarkKe.Framework.Security;
using MarkKe.Generator;
using MarkKe.Quartz;
using MarkKe.System;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddMarkKeDatabase(builder.Configuration);
builder.Services.AddMarkKeFramework(builder.Configuration);
builder.Services.AddMarkKeSystem();
builder.Services.AddMarkKeQuartz();
builder.Services.AddMarkKeGenerator();

builder.Services.AddControllers()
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
    if (seedOnly)
    {
        Console.WriteLine("資料庫結構建立與台灣繁體中文初始資料匯入完成。");
        return;
    }
}

// 設為 Redis 卻連不上時，啟動即失敗並給明確訊息（--seed 只建表的模式不需要快取，略過）
if (!seedOnly) await CachePing.VerifyAtStartupAsync(app.Services, app.Configuration);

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
