namespace ReviewLens.Application.Knowledge.SearchKnowledge;

/// <summary>知識庫查詢的輸入。</summary>
/// <param name="Query">查詢文字。</param>
/// <param name="TopK">回傳筆數。</param>
/// <param name="Strategy">檢索策略；null 時使用目前儲存方式的預設策略。</param>
/// <param name="SourcePaths">只在這些文件（dotnet/docs 路徑）內檢索；null 表示不限。</param>
public sealed record SearchKnowledgeQuery(string Query, int TopK, RetrievalStrategy? Strategy = null, IReadOnlyCollection<string>? SourcePaths = null);

/// <summary>知識庫查詢結果。</summary>
/// <param name="RetrievalMode">實際使用的檢索模式：Hybrid、Vector、Keyword 或 InMemoryKeyword。</param>
/// <param name="Hits">依分數排序的片段。</param>
public sealed record SearchKnowledgeResult(string RetrievalMode, IReadOnlyList<KnowledgeSearchHit> Hits);
