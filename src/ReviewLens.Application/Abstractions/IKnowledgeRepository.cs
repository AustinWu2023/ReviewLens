using ReviewLens.Domain.Knowledge;

namespace ReviewLens.Application.Abstractions;

public interface IKnowledgeRepository
{
    /// <summary>以 (SourceUrl, SourceRevision) 找出已匯入的文件。</summary>
    Task<KnowledgeDocument?> FindBySourceAsync(string sourceUrl, string? sourceRevision, CancellationToken cancellationToken);

    /// <summary>新增文件；若 <paramref name="replaces"/> 不為 null，先移除舊文件與其切塊。</summary>
    Task SaveAsync(KnowledgeDocument document, KnowledgeDocument? replaces, CancellationToken cancellationToken);
}
