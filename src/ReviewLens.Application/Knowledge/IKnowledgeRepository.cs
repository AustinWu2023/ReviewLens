using ReviewLens.Domain.Knowledge;

namespace ReviewLens.Application.Knowledge;

public interface IKnowledgeRepository
{
    /// <summary>以 <see cref="KnowledgeDocument.SourceKey"/> 找出已匯入的文件（含切塊）。</summary>
    Task<KnowledgeDocument?> FindBySourceKeyAsync(string sourceKey, CancellationToken cancellationToken);

    /// <summary>
    /// 新增文件；若 <paramref name="replaces"/> 不為 null，先移除舊文件與其切塊。
    /// <paramref name="embeddings"/> 依 <see cref="KnowledgeDocument.Chunks"/> 的順序對應；不支援向量的儲存方式可忽略。
    /// </summary>
    Task SaveAsync(KnowledgeDocument document, KnowledgeDocument? replaces, ChunkEmbeddings? embeddings, CancellationToken cancellationToken);
}

/// <summary>切塊的向量。</summary>
/// <param name="Model">產生向量的模型名稱。</param>
/// <param name="Vectors">與切塊順序相同的向量。</param>
public sealed record ChunkEmbeddings(string Model, IReadOnlyList<ReadOnlyMemory<float>> Vectors);
