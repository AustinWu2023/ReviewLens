namespace ReviewLens.Api.Features.Health;

public sealed class HealthResponse
{
    public string Status { get; init; } = string.Empty;

    public string Version { get; init; } = string.Empty;

    public DateTimeOffset Timestamp { get; init; }

    /// <summary>外部相依服務狀態。尚未接上的服務為 NotConfigured。</summary>
    public IReadOnlyDictionary<string, string> Dependencies { get; init; } = new Dictionary<string, string>();
}
