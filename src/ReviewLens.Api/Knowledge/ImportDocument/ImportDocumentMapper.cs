using AppKnowledge = ReviewLens.Application.Knowledge.ImportDocument;

namespace ReviewLens.Api.Knowledge.ImportDocument;

public static class ImportDocumentMapper
{
    public static AppKnowledge.ImportDocumentCommand ToCommand(ImportDocumentRequest req) => new(
        req.Title,
        req.SourceUrl,
        req.Content,
        req.SourcePath,
        req.SourceRevision,
        req.Category,
        req.RuleId,
        string.IsNullOrWhiteSpace(req.TargetFramework) ? null : req.TargetFramework,
        req.Kind is { } kind ? KnowledgeContractMapper.ToApplication(kind) : null);

    public static ImportDocumentResponse ToResponse(AppKnowledge.ImportDocumentResult result) => new(
        result.DocumentId,
        ToOutcome(result.Outcome),
        result.ChunkCount,
        result.ContentHash);

    public static ImportOutcome ToOutcome(AppKnowledge.ImportOutcome outcome) => outcome switch
    {
        AppKnowledge.ImportOutcome.Imported => ImportOutcome.Imported,
        AppKnowledge.ImportOutcome.Updated => ImportOutcome.Updated,
        AppKnowledge.ImportOutcome.Unchanged => ImportOutcome.Unchanged,
        _ => throw new ArgumentOutOfRangeException(nameof(outcome), outcome, null),
    };
}
