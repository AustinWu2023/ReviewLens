using FastEndpoints;
using FluentValidation.Results;
using ReviewLens.Application.Knowledge;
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
            s.Description = "設定 PostgreSQL 與 Ollama 時預設為向量檢索（Vector，bge-m3 + pgvector）；mode=Keyword 為 PostgreSQL 全文檢索，mode=Hybrid 為兩者以 Reciprocal Rank Fusion 合併。可用 metadata 篩選（不同條件之間為 AND，同一條件可重複指定、彼此為 OR）：sourcePath（文件路徑）、category（分類）、ruleId（規則編號）、kind（規則類型）、strength（規範強度）、targetFramework（排除最低適用版本比它新的文件）。未設定時使用記憶體內的關鍵字比對（InMemoryKeyword），只支援 mode=Keyword。";
            s.Responses[200] = "檢索結果";
            s.Responses[400] = "輸入驗證失敗，或目前的檢索模式不支援指定的 mode";
        });
    }

    public override async Task HandleAsync(SearchKnowledgeRequest req, CancellationToken ct)
    {
        SearchKnowledgeResult result;
        try
        {
            result = await handler.HandleAsync(SearchKnowledgeMapper.ToQuery(req), ct);
        }
        catch (RetrievalStrategyNotSupportedException ex)
        {
            AddError(new ValidationFailure("mode", ex.Message));
            ThrowIfAnyErrors();
            return;
        }

        await Send.OkAsync(SearchKnowledgeMapper.ToResponse(req.Query, result), ct);
    }
}
