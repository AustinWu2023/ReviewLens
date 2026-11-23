using ReviewLens.Application.Knowledge.SearchKnowledge;
using AppKnowledge = ReviewLens.Application.Knowledge;

namespace ReviewLens.Api.Knowledge.SearchKnowledge;

public static class SearchKnowledgeMapper
{
    public static SearchKnowledgeQuery ToQuery(SearchKnowledgeRequest req) =>
        new(req.Query, req.TopK, req.Mode is { } mode ? ToStrategy(mode) : null, req.SourcePath is { Length: > 0 } paths ? paths : null);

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
                h.Score))
            .ToList());
}
