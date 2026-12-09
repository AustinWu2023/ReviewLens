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

    /// <summary>
    /// 產生 review 內容用的模型。qwen3.6:35b-a3b 是 MoE 模型（每個 token 只啟用約 3B 參數），
    /// Review 評估中規範檢查的找到率與誤報率都優於 qwen3.5:9b，耗時也較短。
    /// </summary>
    public string ChatModel { get; init; } = "qwen3.6:35b-a3b";

    /// <summary>
    /// 產生 review 時的 context 長度（token）。Ollama 預設只有 2048，放不下程式碼與官方片段。
    /// 實際專案中約四分之一的檔案超過 8,000 字元，因此預設 16,384，搭配 <see cref="MaxCodeLength"/> 24,000 字元。
    /// </summary>
    public int ChatContextLength { get; init; } = 16384;

    /// <summary>
    /// 送給模型的程式碼長度上限（字元）。context 要放得下程式碼、最多 8 個官方片段、指示與輸出；
    /// 實測 C# 約 4 個字元一個 token（20,000 字元約 4,600 token），24,000 字元加上片段、指示與輸出約 12,000 token。
    /// 調整 <see cref="ChatContextLength"/> 時一併調整。
    /// </summary>
    public int MaxCodeLength { get; init; } = 24000;

    /// <summary>產生 review 時最多輸出的 token 數。</summary>
    public int MaxOutputTokens { get; init; } = 1500;

    /// <summary>
    /// 是否讓模型先「思考」再回答（Ollama 的 think 參數）。qwen3.5、qwen3.6 等推論模型預設會思考，
    /// 回應時間會大幅增加，且思考內容會佔用輸出上限，因此預設關閉。
    /// 設為 null 時不送出這個參數（不支援思考模式的模型可能因此參數而失敗）。
    /// </summary>
    public bool? ChatThink { get; init; } = false;

    /// <summary>
    /// 是否讓模型提出 Roslyn 以外的額外問題。先前的 qwen2.5:3b 實測常虛構不存在的問題（Review 評估：找到率 0%、誤報率 20.8%），
    /// 因此預設關閉，只讓模型替 Roslyn 診斷撰寫改善建議；摘要由 Roslyn 已確認診斷確定性產生。
    /// 換用模型後先以 scripts/evaluate-review.sh 評估，再決定是否開啟。
    /// </summary>
    public bool AllowAdditionalFindings { get; init; }

    /// <summary>
    /// 開啟額外問題時，是否改用獨立的規範檢查：主要呼叫只寫診斷的改善建議，
    /// 再對每個官方片段各呼叫一次，只問「程式碼是否違反這段規範」，並要求附上規範原文（由驗證器確認原文存在）。
    /// Review 評估中（qwen3.6:35b-a3b），獨立檢查的誤報率為 0%，同一次呼叫找問題則為 81.3%，因此預設開啟。
    /// </summary>
    public bool SeparateGuidelineCheck { get; init; } = true;

    /// <summary>獨立規範檢查最多檢查幾個官方片段（每個片段一次呼叫）：規則查詢的 6 個片段，加上 LLM 挑選的 2 個。</summary>
    public int MaxGuidelineChecks { get; init; } = 8;

    /// <summary>
    /// 開啟額外問題時，是否另外由 LLM 挑選可能違反的規範（描述問題後重新排序候選片段、從章節目錄挑選章節），
    /// 補足規則查詢沒有涵蓋的寫法；每次 Review 多 3 次 LLM 呼叫。
    /// 原型實驗中，驗證案例的預期條目送出比例由 54.2% 提升到 75.0%，原本送出的條目沒有被擠掉，因此預設開啟。
    /// </summary>
    public bool SelectGuidelines { get; init; } = true;

    /// <summary>呼叫 Ollama 的逾時秒數；本機模型第一次載入可能較慢。</summary>
    public int TimeoutSeconds { get; init; } = 120;
}
