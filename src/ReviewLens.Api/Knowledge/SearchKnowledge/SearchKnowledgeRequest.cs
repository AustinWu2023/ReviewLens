namespace ReviewLens.Api.Knowledge.SearchKnowledge;

/// <summary>知識庫查詢請求（查詢參數）。</summary>
/// <param name="Query">自然語言查詢。</param>
/// <param name="TopK">回傳筆數，1–20，預設 5。</param>
/// <param name="Mode">檢索策略：Hybrid、Vector 或 Keyword；不指定時使用預設（PostgreSQL 為 Vector，記憶體模式只支援 Keyword）。</param>
/// <param name="SourcePath">只在這些文件內檢索（Repository 路徑，例如 docs/fundamentals/code-analysis/quality-rules/ca2007.md）；可重複指定，最多 20 個；不指定時不限。</param>
/// <param name="Category">只在這些分類的文件內檢索（例如 Naming、Async），不分大小寫；可重複指定。</param>
/// <param name="RuleId">只在這些規則編號（CAxxxx／IDExxxx）的規則頁內檢索；可重複指定。</param>
/// <param name="Kind">只在這些規則類型的文件內檢索：DesignGuideline、CodingStyle、AnalyzerRule；可重複指定。</param>
/// <param name="Strength">只回傳這些規範強度的片段：Do、Consider、Avoid、DoNot；可重複指定。沒有 ✔️／❌ 標記的片段會被排除。</param>
/// <param name="TargetFramework">目標框架（netX.Y）：排除最低適用版本比它新的文件。</param>
/// <remarks>不同條件之間為 AND，同一條件的多個值之間為 OR。</remarks>
public sealed record SearchKnowledgeRequest(
    string Query,
    int TopK = 5,
    RetrievalStrategy? Mode = null,
    string[]? SourcePath = null,
    string[]? Category = null,
    string[]? RuleId = null,
    GuidelineKind[]? Kind = null,
    GuidelineStrength[]? Strength = null,
    string? TargetFramework = null);

/// <summary>檢索策略（API 對外契約）。</summary>
public enum RetrievalStrategy
{
    /// <summary>向量與關鍵字以 Reciprocal Rank Fusion 合併。</summary>
    Hybrid,

    /// <summary>只用向量（cosine 相似度）。</summary>
    Vector,

    /// <summary>只用關鍵字（全文檢索）。</summary>
    Keyword,
}
