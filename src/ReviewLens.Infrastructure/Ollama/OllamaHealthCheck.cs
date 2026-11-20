using Microsoft.Extensions.Diagnostics.HealthChecks;
using OllamaSharp;

namespace ReviewLens.Infrastructure.Ollama;

/// <summary>確認 Ollama 可連線，且設定的向量模型與對話模型都已下載。</summary>
public sealed class OllamaHealthCheck(IOllamaApiClient client, OllamaOptions options) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        try
        {
            var version = await client.GetVersionAsync(cancellationToken);
            var installed = (await client.ListLocalModelsAsync(cancellationToken))
                .Select(model => NormalizeModelName(model.Name))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            var missing = new[] { options.EmbeddingModel, options.ChatModel }
                .Where(model => !installed.Contains(NormalizeModelName(model)))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            var data = new Dictionary<string, object>
            {
                ["version"] = version.ToString(),
                ["embeddingModel"] = options.EmbeddingModel,
                ["chatModel"] = options.ChatModel,
            };

            if (missing.Count > 0)
            {
                data["missingModels"] = string.Join(", ", missing);
                return HealthCheckResult.Degraded(
                    $"已連線，但缺少模型：{string.Join(", ", missing)}。請執行 ollama pull <模型名稱>。", data: data);
            }

            return HealthCheckResult.Healthy($"Ollama {version}", data);
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or TimeoutException)
        {
            return HealthCheckResult.Unhealthy("無法連線到 Ollama。", ex);
        }
    }

    /// <summary>Ollama 未指定標籤時預設為 latest，例如 bge-m3 等同 bge-m3:latest。</summary>
    private static string NormalizeModelName(string name) => name.Contains(':') ? name : $"{name}:latest";
}
