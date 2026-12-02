namespace ReviewLens.Api.Knowledge.SearchKnowledge;

/// <summary>知識庫查詢結果。</summary>
/// <param name="Query">原始查詢。</param>
/// <param name="RetrievalMode">實際使用的檢索模式：Hybrid、Vector、Keyword（PostgreSQL）或 InMemoryKeyword（記憶體）。</param>
/// <param name="Results">依分數排序的片段。</param>
public sealed record SearchKnowledgeResponse(string Query, string RetrievalMode, IReadOnlyList<KnowledgeSearchResult> Results);

/// <summary>單一知識片段與來源。Score 的意義依檢索模式而定：Vector 為 cosine 相似度、Keyword 為 ts_rank_cd、Hybrid 為 RRF 分數、InMemoryKeyword 為查詢詞命中比例。</summary>
/// <param name="Category">文件分類。</param>
/// <param name="Kind">文件的規則類型。</param>
/// <param name="Strength">片段的規範強度；沒有 ✔️／❌ 標記時為 null。</param>
/// <param name="TargetFramework">文件的最低適用版本；null 表示不限。</param>
public sealed record KnowledgeSearchResult(
    Guid ChunkId,
    Guid DocumentId,
    string Title,
    string? Heading,
    string Content,
    string SourceUrl,
    string? RuleId,
    double Score,
    string? Category,
    GuidelineKind Kind,
    GuidelineStrength? Strength,
    string? TargetFramework);
