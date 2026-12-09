namespace ReviewLens.Web.Health;

/// <summary>GET /health 的結果（ReviewLens.Api 的介面規格）。</summary>
/// <param name="Status">Healthy / Degraded / Unhealthy。</param>
/// <param name="Dependencies">相依服務（PostgreSQL、Ollama）的狀態。</param>
public sealed record HealthResponse(string Status, IReadOnlyDictionary<string, DependencyHealthResponse> Dependencies);

/// <summary>單一相依服務的狀態。</summary>
/// <param name="Status">Healthy / Degraded / Unhealthy / NotConfigured。</param>
/// <param name="Description">狀態說明。</param>
public sealed record DependencyHealthResponse(string Status, string? Description = null);
