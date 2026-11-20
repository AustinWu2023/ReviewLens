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

/// <summary>檢索範圍（Metadata 篩選）。</summary>
/// <param name="SourcePaths">只在這些文件（dotnet/docs 路徑）內檢索；null 表示不限。</param>
public sealed record KnowledgeSearchFilter(IReadOnlyCollection<string>? SourcePaths = null);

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

public sealed record KnowledgeSearchHit(
    Guid ChunkId,
    Guid DocumentId,
    string Title,
    string? Heading,
    string Content,
    string SourceUrl,
    string? RuleId,
    double Score);
