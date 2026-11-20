namespace ReviewLens.Api.Features.Health;

/// <summary>健康檢查結果。</summary>
/// <param name="Status">Healthy / Degraded / Unhealthy。</param>
/// <param name="Version">應用程式版本。</param>
/// <param name="Timestamp">檢查時間（UTC）。</param>
/// <param name="Dependencies">外部相依服務狀態。</param>
public sealed record HealthResponse(
    string Status,
    string Version,
    DateTimeOffset Timestamp,
    IReadOnlyDictionary<string, DependencyHealth> Dependencies);

/// <summary>單一相依服務的狀態。</summary>
/// <param name="Status">Healthy / Degraded / Unhealthy / NotConfigured。</param>
/// <param name="Description">狀態說明。</param>
/// <param name="DurationMs">檢查耗時（毫秒）。</param>
/// <param name="Data">附加資訊，例如伺服器版本。</param>
public sealed record DependencyHealth(
    string Status,
    string? Description = null,
    double? DurationMs = null,
    IReadOnlyDictionary<string, string>? Data = null);
