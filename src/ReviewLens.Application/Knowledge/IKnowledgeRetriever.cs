using ReviewLens.Application.Knowledge.SearchKnowledge;

namespace ReviewLens.Application.Knowledge;

public interface IKnowledgeRetriever
{
    /// <summary>依指定策略檢索；<paramref name="strategy"/> 為 null 時使用預設策略。</summary>
    /// <exception cref="RetrievalStrategyNotSupportedException">目前的儲存方式不支援指定的策略。</exception>
    Task<SearchKnowledgeResult> SearchAsync(
        string query,
        int topK,
        RetrievalStrategy? strategy,
        KnowledgeSearchFilter? filter,
        CancellationToken cancellationToken);
}

/// <summary>檢索範圍（Metadata 篩選）。各條件之間為 AND，同一條件的多個值之間為 OR；null 表示不限。</summary>
/// <param name="SourcePaths">只在這些文件（Repository 路徑）內檢索。</param>
/// <param name="Categories">只在這些分類（例如 Naming、Async）的文件內檢索，不分大小寫。</param>
/// <param name="RuleIds">只在這些規則編號（CAxxxx／IDExxxx）的規則頁內檢索，不分大小寫。</param>
/// <param name="Kinds">只在這些規則類型的文件內檢索。</param>
/// <param name="Strengths">只回傳這些規範強度的片段（沒有 ✔️／❌ 標記的片段會被排除）。</param>
/// <param name="TargetFramework">Review 的目標框架（netX.Y）：排除最低適用版本比它新的文件。</param>
public sealed record KnowledgeSearchFilter(
    IReadOnlyCollection<string>? SourcePaths = null,
    IReadOnlyCollection<string>? Categories = null,
    IReadOnlyCollection<string>? RuleIds = null,
    IReadOnlyCollection<GuidelineKind>? Kinds = null,
    IReadOnlyCollection<GuidelineStrength>? Strengths = null,
    string? TargetFramework = null)
{
    /// <summary>文件是否符合文件層級的條件（路徑、分類、規則編號、規則類型、目標框架）。</summary>
    public bool MatchesDocument(string? sourcePath, string? category, string? ruleId, GuidelineKind kind, string? targetFramework) =>
        (SourcePaths is null || (sourcePath is not null && SourcePaths.Contains(sourcePath, StringComparer.Ordinal))) &&
        (Categories is null || (category is not null && Categories.Contains(category, StringComparer.OrdinalIgnoreCase))) &&
        (RuleIds is null || (ruleId is not null && RuleIds.Contains(ruleId, StringComparer.OrdinalIgnoreCase))) &&
        (Kinds is null || Kinds.Contains(kind)) &&
        TargetFrameworks.IsApplicable(targetFramework, TargetFramework);

    /// <summary>是否有文件層級的條件；沒有時不必先篩選文件。</summary>
    public bool HasDocumentConditions =>
        SourcePaths is not null || Categories is not null || RuleIds is not null || Kinds is not null || TargetFramework is not null;

    /// <summary>片段是否符合片段層級的條件（規範強度）。</summary>
    public bool MatchesChunk(GuidelineStrength? strength) =>
        Strengths is null || (strength is { } value && Strengths.Contains(value));
}

/// <summary>檢索策略。</summary>
public enum RetrievalStrategy
{
    /// <summary>向量與關鍵字的結果以 Reciprocal Rank Fusion 合併。</summary>
    Hybrid,

    /// <summary>只用向量（cosine 相似度）。</summary>
    Vector,

    /// <summary>只用關鍵字（全文檢索）。</summary>
    Keyword,
}

/// <summary>目前的儲存方式不支援指定的檢索策略，例如記憶體模式只支援關鍵字。</summary>
public sealed class RetrievalStrategyNotSupportedException(RetrievalStrategy strategy, string retrievalMode)
    : Exception($"目前的檢索模式（{retrievalMode}）不支援 {strategy}。")
{
    public RetrievalStrategy Strategy { get; } = strategy;
}

/// <summary>檢索到的片段與所屬文件的 metadata。</summary>
/// <param name="Category">文件分類。</param>
/// <param name="Kind">文件的規則類型。</param>
/// <param name="Strength">片段的規範強度；沒有 ✔️／❌ 標記時為 null。</param>
/// <param name="TargetFramework">文件的最低適用版本；null 表示不限。</param>
public sealed record KnowledgeSearchHit(
    Guid ChunkId,
    Guid DocumentId,
    string Title,
    string? Heading,
    string Content,
    string SourceUrl,
    string? RuleId,
    double Score,
    string? Category = null,
    GuidelineKind Kind = GuidelineKind.DesignGuideline,
    GuidelineStrength? Strength = null,
    string? TargetFramework = null);
