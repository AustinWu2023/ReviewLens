namespace ReviewLens.Api.Knowledge.SearchKnowledge;

/// <summary>知識庫查詢請求（查詢參數）。</summary>
/// <param name="Query">自然語言查詢。</param>
/// <param name="TopK">回傳筆數，1–20，預設 5。</param>
/// <param name="Mode">檢索策略：Hybrid、Vector 或 Keyword；不指定時使用預設（PostgreSQL 為 Vector，記憶體模式只支援 Keyword）。</param>
public sealed record SearchKnowledgeRequest(string Query, int TopK = 5, RetrievalStrategy? Mode = null);

/// <summary>檢索策略（API 對外契約）。</summary>
public enum RetrievalStrategy
{
    /// <summary>向量與關鍵字以 Reciprocal Rank Fusion 合併。</summary>
    Hybrid,

    /// <summary>只用向量（cosine 相似度）。</summary>
    Vector,

    /// <summary>只用關鍵字（全文檢索）。</summary>
    Keyword,
}
