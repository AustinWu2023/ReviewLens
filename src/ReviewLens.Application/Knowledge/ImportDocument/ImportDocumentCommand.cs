namespace ReviewLens.Application.Knowledge.ImportDocument;

public sealed record ImportDocumentCommand(
    string Title,
    string SourceUrl,
    string Content,
    string? SourcePath,
    string? SourceRevision,
    string? Category,
    string? RuleId,
    string? TargetFramework);

public enum ImportOutcome
{
    /// <summary>新文件，已匯入。</summary>
    Imported,

    /// <summary>同來源的文件內容有變動，已重新匯入。</summary>
    Updated,

    /// <summary>內容雜湊相同，略過。</summary>
    Unchanged,
}

public sealed record ImportDocumentResult(Guid DocumentId, ImportOutcome Outcome, int ChunkCount, string ContentHash);
