using ReviewLens.Domain.Common;
using ReviewLens.Domain.Knowledge;

namespace ReviewLens.Application.Knowledge.ImportDocument;

/// <summary>Use case：匯入官方 Markdown 文件到知識庫。</summary>
public sealed class ImportDocumentHandler(
    IKnowledgeRepository repository,
    IDocumentChunker chunker,
    TimeProvider timeProvider)
{
    public async Task<ImportDocumentResult> HandleAsync(ImportDocumentCommand command, CancellationToken cancellationToken)
    {
        var hash = ContentHash.Compute(command.Content);
        var existing = await repository.FindBySourceAsync(command.SourceUrl, command.SourceRevision, cancellationToken);

        if (existing is not null && existing.ContentHash == hash)
        {
            return new ImportDocumentResult(existing.Id.Value, ImportOutcome.Unchanged, existing.Chunks.Count, hash.Value);
        }

        var document = KnowledgeDocument.Create(
            command.Title,
            command.SourceUrl,
            hash,
            timeProvider.GetUtcNow(),
            command.SourcePath,
            command.SourceRevision,
            command.Category,
            string.IsNullOrEmpty(command.RuleId) ? null : RuleId.Create(command.RuleId),
            command.TargetFramework);

        foreach (var chunk in chunker.Chunk(command.Content))
        {
            document.AddChunk(chunk.Heading, chunk.Content);
        }

        await repository.SaveAsync(document, existing, cancellationToken);

        var outcome = existing is null ? ImportOutcome.Imported : ImportOutcome.Updated;
        return new ImportDocumentResult(document.Id.Value, outcome, document.Chunks.Count, hash.Value);
    }
}
