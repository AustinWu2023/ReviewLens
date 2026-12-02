namespace ReviewLens.Application.Knowledge.SearchKnowledge;

/// <summary>知識庫查詢的輸入。篩選條件之間為 AND，同一條件的多個值之間為 OR；null 表示不限。</summary>
/// <param name="Query">查詢文字。</param>
/// <param name="TopK">回傳筆數。</param>
/// <param name="Strategy">檢索策略；null 時使用目前儲存方式的預設策略。</param>
/// <param name="SourcePaths">只在這些文件（Repository 路徑）內檢索。</param>
/// <param name="Categories">只在這些分類的文件內檢索。</param>
/// <param name="RuleIds">只在這些規則編號的規則頁內檢索。</param>
/// <param name="Kinds">只在這些規則類型的文件內檢索。</param>
/// <param name="Strengths">只回傳這些規範強度的片段。</param>
/// <param name="TargetFramework">排除最低適用版本比它新的文件。</param>
public sealed record SearchKnowledgeQuery(
    string Query,
    int TopK,
    RetrievalStrategy? Strategy = null,
    IReadOnlyCollection<string>? SourcePaths = null,
    IReadOnlyCollection<string>? Categories = null,
    IReadOnlyCollection<string>? RuleIds = null,
    IReadOnlyCollection<GuidelineKind>? Kinds = null,
    IReadOnlyCollection<GuidelineStrength>? Strengths = null,
    string? TargetFramework = null);

/// <summary>知識庫查詢結果。</summary>
/// <param name="RetrievalMode">實際使用的檢索模式：Hybrid、Vector、Keyword 或 InMemoryKeyword。</param>
/// <param name="Hits">依分數排序的片段。</param>
public sealed record SearchKnowledgeResult(string RetrievalMode, IReadOnlyList<KnowledgeSearchHit> Hits);
