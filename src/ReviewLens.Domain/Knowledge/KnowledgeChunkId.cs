namespace ReviewLens.Domain.Knowledge;

/// <summary>KnowledgeChunk 的強型別識別碼。</summary>
public readonly record struct KnowledgeChunkId(Guid Value)
{
    public static KnowledgeChunkId New() => new(Guid.NewGuid());

    public override string ToString() => Value.ToString();
}
