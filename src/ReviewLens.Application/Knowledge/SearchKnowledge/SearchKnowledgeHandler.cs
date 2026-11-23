namespace ReviewLens.Application.Knowledge.SearchKnowledge;

/// <summary>Use case：查詢知識庫 Top-K 片段與來源。</summary>
public sealed class SearchKnowledgeHandler(IKnowledgeRetriever retriever)
{
    public Task<SearchKnowledgeResult> HandleAsync(SearchKnowledgeQuery query, CancellationToken cancellationToken) =>
        retriever.SearchAsync(
            query.Query,
            query.TopK,
            query.Strategy,
            query.SourcePaths is null ? null : new KnowledgeSearchFilter(query.SourcePaths),
            cancellationToken);
}
