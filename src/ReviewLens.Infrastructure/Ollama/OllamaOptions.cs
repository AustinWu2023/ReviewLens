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

    /// <summary>產生 review 時的 context 長度（token）。Ollama 預設只有 2048，放不下程式碼與官方片段。</summary>
    public int ChatContextLength { get; init; } = 8192;

    /// <summary>產生 review 時最多輸出的 token 數。</summary>
    public int MaxOutputTokens { get; init; } = 1500;

    /// <summary>
    /// 是否讓模型提出 Roslyn 以外的額外問題。qwen2.5:3b 實測常虛構不存在的問題或照抄範例，因此預設關閉，
    /// 只讓模型替 Roslyn 診斷撰寫改善建議；摘要由 Roslyn 已確認診斷確定性產生。換用較大的模型後可以開啟。
    /// </summary>
    public bool AllowAdditionalFindings { get; init; }

    /// <summary>呼叫 Ollama 的逾時秒數；本機模型第一次載入可能較慢。</summary>
    public int TimeoutSeconds { get; init; } = 120;
}
