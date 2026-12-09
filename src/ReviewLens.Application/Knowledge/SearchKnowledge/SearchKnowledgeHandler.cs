namespace ReviewLens.Application.Knowledge.SearchKnowledge;

/// <summary>Use case：查詢知識庫 Top-K 片段與來源。</summary>
public sealed class SearchKnowledgeHandler(IKnowledgeRetriever retriever)
{
    public Task<SearchKnowledgeResult> HandleAsync(SearchKnowledgeQuery query, CancellationToken cancellationToken) =>
        retriever.SearchAsync(query.Query, query.TopK, query.Strategy, ToFilter(query), cancellationToken);

    /// <summary>沒有任何篩選條件時回傳 null（不限範圍）。</summary>
    internal static KnowledgeSearchFilter? ToFilter(SearchKnowledgeQuery query)
    {
        var filter = new KnowledgeSearchFilter(
            query.SourcePaths, query.Categories, query.RuleIds, query.Kinds, query.Strengths, query.TargetFramework);
        return filter == new KnowledgeSearchFilter() ? null : filter;
    }
}
