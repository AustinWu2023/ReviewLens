using System.Reflection;
using FastEndpoints;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace ReviewLens.Api.Health;

public sealed class HealthEndpoint(HealthCheckService healthCheckService, TimeProvider timeProvider)
    : EndpointWithoutRequest<HealthResponse>
{
    private const string NotConfigured = "NotConfigured";

    /// <summary>預期的相依服務；未註冊健康檢查者顯示 NotConfigured。</summary>
    private static readonly IReadOnlyDictionary<string, string> ExpectedDependencies = new Dictionary<string, string>
    {
        ["PostgreSQL"] = "未設定 ConnectionStrings:ReviewLens。",
        ["Ollama"] = "未設定 Ollama:BaseUrl。",
    };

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
            s.Description = "檢查 PostgreSQL 連線與 pgvector 擴充，以及 Ollama 連線與模型是否已下載；未設定時顯示 NotConfigured。任一相依服務 Unhealthy 時回傳 503。";
            s.Responses[200] = "Healthy 或 Degraded";
            s.Responses[503] = "至少一個相依服務 Unhealthy";
        });
    }

    public override async Task HandleAsync(CancellationToken ct)
    {
        var report = await healthCheckService.CheckHealthAsync(ct);

        var dependencies = report.Entries.ToDictionary(
            entry => entry.Key,
            entry => new DependencyHealth(
                entry.Value.Status.ToString(),
                entry.Value.Description,
                Math.Round(entry.Value.Duration.TotalMilliseconds, 1),
                entry.Value.Data.Count > 0
                    ? entry.Value.Data.ToDictionary(kv => kv.Key, kv => kv.Value?.ToString() ?? string.Empty)
                    : null));

        foreach (var (name, description) in ExpectedDependencies)
        {
            dependencies.TryAdd(name, new DependencyHealth(NotConfigured, description));
        }

        var response = new HealthResponse(report.Status.ToString(), AppVersion, timeProvider.GetUtcNow(), dependencies);
        var statusCode = report.Status == HealthStatus.Unhealthy ? 503 : 200;
        await Send.ResponseAsync(response, statusCode, ct);
    }
}
