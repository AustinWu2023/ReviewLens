using FastEndpoints;
using ReviewLens.Application.Knowledge.SearchKnowledge;

namespace ReviewLens.Api.Knowledge.SearchKnowledge;

public sealed class SearchKnowledgeEndpoint(SearchKnowledgeHandler handler)
    : Endpoint<SearchKnowledgeRequest, SearchKnowledgeResponse>
{
    public override void Configure()
    {
        Get("/api/knowledge/search");
        AllowAnonymous();
        Description(b => b.WithTags("Knowledge").ProducesProblemDetails(400));
        Summary(s =>
        {
            s.Summary = "查詢知識庫 Top-K 片段與來源";
            s.Description = "設定 PostgreSQL 與 Ollama 時以 bge-m3 + pgvector 做語意檢索（RetrievalMode = PgVector），Score 為 cosine 相似度；否則使用記憶體內的關鍵字比對（RetrievalMode = InMemoryKeyword），Score 為查詢詞命中比例。";
            s.Responses[200] = "檢索結果";
            s.Responses[400] = "輸入驗證失敗";
        });
    }

    public override async Task HandleAsync(SearchKnowledgeRequest req, CancellationToken ct)
    {
        var result = await handler.HandleAsync(new SearchKnowledgeQuery(req.Query, req.TopK), ct);
        await Send.OkAsync(SearchKnowledgeMapper.ToResponse(req.Query, result), ct);
    }
}
