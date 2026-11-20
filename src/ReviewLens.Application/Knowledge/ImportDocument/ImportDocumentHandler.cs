using ReviewLens.Application.Common;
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
        var hash = ContentHash.Sha256(command.Content);
        var existing = await repository.FindBySourceAsync(command.SourceUrl, command.SourceRevision, cancellationToken);

        if (existing is not null && existing.ContentHash == hash)
        {
            return new ImportDocumentResult(existing.Id, ImportOutcome.Unchanged, existing.Chunks.Count, hash);
        }

        var chunks = chunker.Chunk(command.Content).Select(c => (c.Heading, c.Content));
        var document = KnowledgeDocument.Create(
            command.Title,
            command.SourceUrl,
            hash,
            timeProvider.GetUtcNow(),
            chunks,
            command.SourcePath,
            command.SourceRevision,
            command.Category,
            command.RuleId,
            command.TargetFramework);

        await repository.SaveAsync(document, existing, cancellationToken);

        var outcome = existing is null ? ImportOutcome.Imported : ImportOutcome.Updated;
        return new ImportDocumentResult(document.Id, outcome, document.Chunks.Count, hash);
    }
}
