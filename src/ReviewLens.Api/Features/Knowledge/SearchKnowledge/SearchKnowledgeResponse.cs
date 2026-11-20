namespace ReviewLens.Api.Features.Knowledge.SearchKnowledge;

public sealed class SearchKnowledgeResponse
{
    public string Query { get; init; } = string.Empty;

    /// <summary>檢索模式。目前為 InMemoryKeyword（關鍵字比對），接上 pgvector 後改為向量檢索。</summary>
    public string RetrievalMode { get; init; } = string.Empty;

    public IReadOnlyList<KnowledgeSearchResult> Results { get; init; } = [];
}

public sealed class KnowledgeSearchResult
{
    public Guid ChunkId { get; init; }

    public Guid DocumentId { get; init; }

    public string Title { get; init; } = string.Empty;

    public string? Heading { get; init; }

    public string Content { get; init; } = string.Empty;

    public string SourceUrl { get; init; } = string.Empty;

    public string? RuleId { get; init; }

    public double Score { get; init; }
}
