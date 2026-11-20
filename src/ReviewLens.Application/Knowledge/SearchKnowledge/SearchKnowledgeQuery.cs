namespace ReviewLens.Application.Knowledge.SearchKnowledge;

/// <summary>知識庫查詢的輸入。</summary>
public sealed record SearchKnowledgeQuery(string Query, int TopK);

/// <summary>知識庫查詢結果。</summary>
/// <param name="RetrievalMode">實際使用的檢索模式，例如 InMemoryKeyword、PgVector。</param>
/// <param name="Hits">依分數排序的片段。</param>
public sealed record SearchKnowledgeResult(string RetrievalMode, IReadOnlyList<KnowledgeSearchHit> Hits);
