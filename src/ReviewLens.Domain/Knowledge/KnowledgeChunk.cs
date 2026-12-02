using ReviewLens.Domain.Common;

namespace ReviewLens.Domain.Knowledge;

/// <summary>官方文件的切塊片段（KnowledgeDocument 內的 Entity），只能由 KnowledgeDocument 建立。</summary>
public sealed class KnowledgeChunk : Entity<KnowledgeChunkId>
{
    internal KnowledgeChunk(KnowledgeChunkId id, KnowledgeDocumentId documentId, int chunkIndex, string? heading, string content, GuidelineStrength? strength)
        : base(id)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(chunkIndex);
        ArgumentException.ThrowIfNullOrWhiteSpace(content);

        DocumentId = documentId;
        ChunkIndex = chunkIndex;
        Heading = heading;
        Content = content;
        Strength = strength;
    }

    public KnowledgeDocumentId DocumentId { get; }

    public int ChunkIndex { get; }

    public string? Heading { get; }

    public string Content { get; }

    /// <summary>Framework Design Guidelines 條目的強度（✔️ DO、❌ AVOID 等）；沒有標記時為 null。</summary>
    public GuidelineStrength? Strength { get; }
}
