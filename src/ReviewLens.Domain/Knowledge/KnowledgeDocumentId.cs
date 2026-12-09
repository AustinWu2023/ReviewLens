namespace ReviewLens.Domain.Knowledge;

/// <summary>KnowledgeDocument 的強型別識別碼。</summary>
public readonly record struct KnowledgeDocumentId(Guid Value)
{
    public static KnowledgeDocumentId New() => new(Guid.NewGuid());

    public override string ToString() => Value.ToString();
}
