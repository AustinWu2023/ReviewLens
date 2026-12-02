using ReviewLens.Application.Knowledge.SearchKnowledge;
using AppKnowledge = ReviewLens.Application.Knowledge;

namespace ReviewLens.Api.Knowledge.SearchKnowledge;

public static class SearchKnowledgeMapper
{
    public static SearchKnowledgeQuery ToQuery(SearchKnowledgeRequest req) => new(
        req.Query,
        req.TopK,
        req.Mode is { } mode ? ToStrategy(mode) : null,
        NullIfEmpty(req.SourcePath),
        NullIfEmpty(req.Category),
        NullIfEmpty(req.RuleId),
        NullIfEmpty(req.Kind?.Select(KnowledgeContractMapper.ToApplication).ToArray()),
        NullIfEmpty(req.Strength?.Select(KnowledgeContractMapper.ToApplication).ToArray()),
        string.IsNullOrWhiteSpace(req.TargetFramework) ? null : req.TargetFramework);

    private static T[]? NullIfEmpty<T>(T[]? values) => values is { Length: > 0 } ? values : null;

    public static AppKnowledge.RetrievalStrategy ToStrategy(RetrievalStrategy mode) => mode switch
    {
        RetrievalStrategy.Hybrid => AppKnowledge.RetrievalStrategy.Hybrid,
        RetrievalStrategy.Vector => AppKnowledge.RetrievalStrategy.Vector,
        RetrievalStrategy.Keyword => AppKnowledge.RetrievalStrategy.Keyword,
        _ => throw new ArgumentOutOfRangeException(nameof(mode), mode, null),
    };

    public static SearchKnowledgeResponse ToResponse(string query, SearchKnowledgeResult result) => new(
        query,
        result.RetrievalMode,
        result.Hits
            .Select(h => new KnowledgeSearchResult(
                h.ChunkId,
                h.DocumentId,
                h.Title,
                h.Heading,
                h.Content,
                h.SourceUrl,
                h.RuleId,
                h.Score,
                h.Category,
                KnowledgeContractMapper.ToContract(h.Kind),
                h.Strength is { } strength ? KnowledgeContractMapper.ToContract(strength) : null,
                h.TargetFramework))
            .ToList());
}
