namespace ReviewLens.Api.Features.Knowledge.SearchKnowledge;

public sealed class SearchKnowledgeRequest
{
    /// <summary>自然語言查詢。</summary>
    public string Query { get; init; } = string.Empty;

    /// <summary>回傳筆數，1–20，預設 5。</summary>
    public int TopK { get; init; } = 5;
}
