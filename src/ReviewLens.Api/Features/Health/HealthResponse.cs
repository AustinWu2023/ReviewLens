namespace ReviewLens.Api.Features.Health;

public sealed class HealthResponse
{
    /// <summary>Healthy / Degraded / Unhealthy。</summary>
    public string Status { get; init; } = string.Empty;

    public string Version { get; init; } = string.Empty;

    public DateTimeOffset Timestamp { get; init; }

    /// <summary>外部相依服務狀態。</summary>
    public IReadOnlyDictionary<string, DependencyHealth> Dependencies { get; init; } = new Dictionary<string, DependencyHealth>();
}

public sealed class DependencyHealth
{
    /// <summary>Healthy / Degraded / Unhealthy / NotConfigured。</summary>
    public string Status { get; init; } = string.Empty;

    public string? Description { get; init; }

    public double? DurationMs { get; init; }

    public IReadOnlyDictionary<string, object>? Data { get; init; }
}
