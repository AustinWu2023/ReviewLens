using System.Text.Json.Serialization;
using FastEndpoints;
using FastEndpoints.Swagger;
using ReviewLens.Application;
using ReviewLens.Infrastructure;

var builder = WebApplication.CreateBuilder(args);

// 限制請求大小（計畫書第 11 節：設定請求大小上限）。
builder.WebHost.ConfigureKestrel(options => options.Limits.MaxRequestBodySize = 2 * 1024 * 1024);

builder.Services
    .AddApplication()
    .AddInfrastructure(builder.Configuration)
    .AddFastEndpoints()
    .SwaggerDocument(options =>
    {
        options.ShortSchemaNames = true;
        options.RemoveEmptyRequestSchema = true;
        options.AutoTagPathSegmentIndex = 0;
        options.DocumentSettings = settings =>
        {
            settings.Title = "ReviewLens API";
            settings.Version = "v1";
            settings.Description = "以 Microsoft 官方 .NET 文件為知識來源的 AI Code Review API。設定 PostgreSQL 時 Review 與知識庫存進資料庫，知識庫以 bge-m3 + pgvector 做語意檢索（需要 Ollama）；未設定時存在記憶體。尚未接上 Roslyn 與 LLM 產生 Review。";
        };
    });

var app = builder.Build();

app.UseFastEndpoints(config =>
    {
        config.Errors.UseProblemDetails();
        config.Endpoints.ShortNames = true; // operationId 只用類別名稱，搬移命名空間時不會改變
        config.Serializer.Options.Converters.Add(new JsonStringEnumConverter());
    })
    .UseSwaggerGen();

app.MapGet("/", () => Results.Redirect("/swagger")).ExcludeFromDescription();

// Development 與 CI Smoke Test 設定 Database:MigrateOnStartup=true，啟動時自動建立 / 更新資料表。
await app.Services.MigrateDatabaseAsync(app.Configuration);

await app.RunAsync();

/// <summary>供整合測試的 WebApplicationFactory 使用。</summary>
public partial class Program;
