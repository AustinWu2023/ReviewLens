namespace ReviewLens.Api.Features.Knowledge.SearchKnowledge;

/// <summary>知識庫查詢請求（查詢參數）。</summary>
/// <param name="Query">自然語言查詢。</param>
/// <param name="TopK">回傳筆數，1–20，預設 5。</param>
public sealed record SearchKnowledgeRequest(string Query, int TopK = 5);
