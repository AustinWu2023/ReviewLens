namespace ReviewLens.Infrastructure.Ollama;

/// <summary>Ollama 連線與模型設定（設定區段 <c>Ollama</c>）。</summary>
public sealed class OllamaOptions
{
    public const string SectionName = "Ollama";

    /// <summary>Ollama 服務位址，例如 http://localhost:11434；未設定時不接上 Ollama。</summary>
    public string? BaseUrl { get; init; }

    /// <summary>產生向量用的模型。</summary>
    public string EmbeddingModel { get; init; } = "bge-m3";

    /// <summary>向量模型的輸出維度（bge-m3 為 1024）。</summary>
    public int EmbeddingDimensions { get; init; } = 1024;

    /// <summary>產生 review 內容用的模型。</summary>
    public string ChatModel { get; init; } = "qwen2.5:3b";

    /// <summary>呼叫 Ollama 的逾時秒數；本機模型第一次載入可能較慢。</summary>
    public int TimeoutSeconds { get; init; } = 120;
}
