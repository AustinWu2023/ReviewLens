using System.Reflection;
using FastEndpoints;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using ReviewLens.Infrastructure;

namespace ReviewLens.Api.Features.Health;

public sealed class HealthEndpoint(HealthCheckService healthCheckService, TimeProvider timeProvider)
    : EndpointWithoutRequest<HealthResponse>
{
    private const string NotConfigured = "NotConfigured";

    private static readonly string AppVersion =
        typeof(HealthEndpoint).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
        ?? "unknown";

    public override void Configure()
    {
        Get("/health");
        AllowAnonymous();
        Description(b => b.WithTags("Health").Produces<HealthResponse>(503));
        Summary(s =>
        {
            s.Summary = "應用程式健康檢查";
            s.Description = "檢查 PostgreSQL 連線與 pgvector 擴充；未設定連線字串時顯示 NotConfigured。Ollama 尚未接上。任一相依服務 Unhealthy 時回傳 503。";
            s.Responses[200] = "Healthy 或 Degraded";
            s.Responses[503] = "至少一個相依服務 Unhealthy";
        });
    }

    public override async Task HandleAsync(CancellationToken ct)
    {
        var report = await healthCheckService.CheckHealthAsync(ct);

        var dependencies = new Dictionary<string, DependencyHealth>
        {
            [DependencyInjection.PostgresHealthCheckName] = ToDependency(report, DependencyInjection.PostgresHealthCheckName),
            ["Ollama"] = new() { Status = NotConfigured, Description = "尚未接上 Ollama。" },
        };

        var response = new HealthResponse
        {
            Status = report.Status.ToString(),
            Version = AppVersion,
            Timestamp = timeProvider.GetUtcNow(),
            Dependencies = dependencies,
        };

        var statusCode = report.Status == HealthStatus.Unhealthy ? 503 : 200;
        await Send.ResponseAsync(response, statusCode, ct);
    }

    private static DependencyHealth ToDependency(HealthReport report, string name) =>
        report.Entries.TryGetValue(name, out var entry)
            ? new DependencyHealth
            {
                Status = entry.Status.ToString(),
                Description = entry.Description,
                DurationMs = Math.Round(entry.Duration.TotalMilliseconds, 1),
                Data = entry.Data.Count > 0 ? entry.Data.ToDictionary(kv => kv.Key, kv => kv.Value) : null,
            }
            : new DependencyHealth { Status = NotConfigured, Description = "未設定 ConnectionStrings:ReviewLens。" };
}
