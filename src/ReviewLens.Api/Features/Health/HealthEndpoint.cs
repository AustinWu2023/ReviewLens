using System.Reflection;
using FastEndpoints;

namespace ReviewLens.Api.Features.Health;

public sealed class HealthEndpoint(TimeProvider timeProvider) : EndpointWithoutRequest<HealthResponse>
{
    private static readonly string AppVersion =
        typeof(HealthEndpoint).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
        ?? "unknown";

    public override void Configure()
    {
        Get("/health");
        AllowAnonymous();
        Description(b => b.WithTags("Health"));
        Summary(s =>
        {
            s.Summary = "應用程式健康檢查";
            s.Description = "目前只檢查 API 本身；PostgreSQL 與 Ollama 尚未接上，顯示為 NotConfigured。";
        });
    }

    public override Task HandleAsync(CancellationToken ct) =>
        Send.OkAsync(
            new HealthResponse
            {
                Status = "Healthy",
                Version = AppVersion,
                Timestamp = timeProvider.GetUtcNow(),
                Dependencies = new Dictionary<string, string>
                {
                    ["PostgreSQL"] = "NotConfigured",
                    ["Ollama"] = "NotConfigured",
                },
            },
            ct);
}
