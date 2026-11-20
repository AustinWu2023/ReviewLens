namespace ReviewLens.Api.Features.Knowledge.SearchKnowledge;

/// <summary>知識庫查詢結果。</summary>
/// <param name="Query">原始查詢。</param>
/// <param name="RetrievalMode">檢索模式。目前為 InMemoryKeyword（關鍵字比對），接上 pgvector 後改為向量檢索。</param>
/// <param name="Results">依分數排序的片段。</param>
public sealed record SearchKnowledgeResponse(string Query, string RetrievalMode, IReadOnlyList<KnowledgeSearchResult> Results);

/// <summary>單一知識片段與來源。</summary>
public sealed record KnowledgeSearchResult(
    Guid ChunkId,
    Guid DocumentId,
    string Title,
    string? Heading,
    string Content,
    string SourceUrl,
    string? RuleId,
    double Score);
