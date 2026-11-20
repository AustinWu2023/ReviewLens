using ReviewLens.Application.Knowledge.SearchKnowledge;

namespace ReviewLens.Api.Knowledge.SearchKnowledge;

public static class SearchKnowledgeMapper
{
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
