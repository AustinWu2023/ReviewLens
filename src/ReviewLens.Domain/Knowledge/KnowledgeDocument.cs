namespace ReviewLens.Domain.Knowledge;

/// <summary>匯入的官方文件與其切塊。</summary>
public sealed class KnowledgeDocument
{
    private readonly List<KnowledgeChunk> _chunks = [];

    private KnowledgeDocument(Guid id) => Id = id;

    public Guid Id { get; }

    public required string Title { get; init; }

    public required string SourceUrl { get; init; }

    public string? SourcePath { get; init; }

    /// <summary>Git commit 或版本識別。</summary>
    public string? SourceRevision { get; init; }

    public string? Category { get; init; }

    /// <summary>CAxxxx / IDExxxx 規則代碼。</summary>
    public string? RuleId { get; init; }

    public string? TargetFramework { get; init; }

    public required string ContentHash { get; init; }

    public required DateTimeOffset ImportedAt { get; init; }

    public IReadOnlyList<KnowledgeChunk> Chunks => _chunks;

    public static KnowledgeDocument Create(
        string title,
        string sourceUrl,
        string contentHash,
        DateTimeOffset importedAt,
        IEnumerable<(string? Heading, string Content)> chunks,
        string? sourcePath = null,
        string? sourceRevision = null,
        string? category = null,
        string? ruleId = null,
        string? targetFramework = null)
    {
        var document = new KnowledgeDocument(Guid.NewGuid())
        {
            Title = title,
            SourceUrl = sourceUrl,
            SourcePath = sourcePath,
            SourceRevision = sourceRevision,
            Category = category,
            RuleId = ruleId,
            TargetFramework = targetFramework,
            ContentHash = contentHash,
            ImportedAt = importedAt,
        };

        var index = 0;
        foreach (var (heading, content) in chunks)
        {
            document._chunks.Add(new KnowledgeChunk(Guid.NewGuid(), document.Id, index++, heading, content));
        }

        return document;
    }
}
