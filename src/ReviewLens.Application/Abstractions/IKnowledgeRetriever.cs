namespace ReviewLens.Application.Abstractions;

public interface IKnowledgeRetriever
{
    /// <summary>檢索模式名稱，例如 InMemoryKeyword、PgVector。</summary>
    string Mode { get; }

    Task<IReadOnlyList<KnowledgeSearchHit>> SearchAsync(string query, int topK, CancellationToken cancellationToken);
}

public sealed record KnowledgeSearchHit(
    Guid ChunkId,
    Guid DocumentId,
    string Title,
    string? Heading,
    string Content,
    string SourceUrl,
    string? RuleId,
    double Score);
