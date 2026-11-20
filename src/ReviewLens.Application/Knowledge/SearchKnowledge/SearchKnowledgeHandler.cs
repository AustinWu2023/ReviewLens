namespace ReviewLens.Application.Knowledge.SearchKnowledge;

/// <summary>Use case：查詢知識庫 Top-K 片段與來源。</summary>
public sealed class SearchKnowledgeHandler(IKnowledgeRetriever retriever)
{
    public async Task<SearchKnowledgeResult> HandleAsync(SearchKnowledgeQuery query, CancellationToken cancellationToken)
    {
        var hits = await retriever.SearchAsync(query.Query, query.TopK, cancellationToken);
        return new SearchKnowledgeResult(retriever.Mode, hits);
    }
}
