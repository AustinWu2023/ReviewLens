using Microsoft.Extensions.Diagnostics.HealthChecks;
using Npgsql;

namespace ReviewLens.Infrastructure.Persistence;

/// <summary>確認 PostgreSQL 可連線，且 pgvector 擴充已啟用。</summary>
public sealed class PostgresHealthCheck(NpgsqlDataSource dataSource) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        try
        {
            await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
            await using var command = new NpgsqlCommand(
                "SELECT extversion FROM pg_extension WHERE extname = 'vector'", connection);
            var pgvectorVersion = await command.ExecuteScalarAsync(cancellationToken) as string;

            var data = new Dictionary<string, object>
            {
                ["serverVersion"] = connection.PostgreSqlVersion.ToString(),
                ["pgvector"] = pgvectorVersion ?? "not installed",
            };

            return pgvectorVersion is null
                ? HealthCheckResult.Degraded("已連線，但 pgvector 擴充未啟用。", data: data)
                : HealthCheckResult.Healthy($"PostgreSQL {connection.PostgreSqlVersion}，pgvector {pgvectorVersion}", data);
        }
        catch (Exception ex) when (ex is NpgsqlException or OperationCanceledException or TimeoutException)
        {
            return HealthCheckResult.Unhealthy("無法連線到 PostgreSQL。", ex);
        }
    }
}
