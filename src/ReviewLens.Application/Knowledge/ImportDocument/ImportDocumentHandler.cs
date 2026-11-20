using ReviewLens.Domain.Common;
using ReviewLens.Domain.Knowledge;

namespace ReviewLens.Application.Knowledge.ImportDocument;

/// <summary>Use case：匯入官方 Markdown 文件到知識庫。</summary>
/// <param name="embedder">沒有設定 Ollama 時為 null，此時只保存文字，不產生向量。</param>
public sealed class ImportDocumentHandler(
    IKnowledgeRepository repository,
    IDocumentChunker chunker,
    TimeProvider timeProvider,
    ITextEmbedder? embedder = null)
{
    public async Task<ImportDocumentResult> HandleAsync(ImportDocumentCommand command, CancellationToken cancellationToken)
    {
        var hash = ContentHash.Compute(command.Content);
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

        // 以 SourceKey（路徑優先）判斷是否為同一份文件；版本不同但內容相同時視為未變更。
        var existing = await repository.FindBySourceKeyAsync(document.SourceKey, cancellationToken);
        if (existing is not null && existing.ContentHash == hash)
        {
            return new ImportDocumentResult(existing.Id.Value, ImportOutcome.Unchanged, existing.Chunks.Count, hash.Value);
        }

        foreach (var chunk in chunker.Chunk(command.Content))
        {
            document.AddChunk(chunk.Heading, chunk.Content);
        }

        var embeddings = await EmbedChunksAsync(document, cancellationToken);
        await repository.SaveAsync(document, existing, embeddings, cancellationToken);

        var outcome = existing is null ? ImportOutcome.Imported : ImportOutcome.Updated;
        return new ImportDocumentResult(document.Id.Value, outcome, document.Chunks.Count, hash.Value);
    }

    private async Task<ChunkEmbeddings?> EmbedChunksAsync(KnowledgeDocument document, CancellationToken cancellationToken)
    {
        if (embedder is null || document.Chunks.Count == 0)
        {
            return null;
        }

        // 標題與章節名稱一起向量化，讓片段在脫離原文時仍保有上下文。
        var texts = document.Chunks.Select(c => EmbeddingText(document.Title, c.Heading, c.Content)).ToList();
        var vectors = await embedder.EmbedAsync(texts, cancellationToken);
        return new ChunkEmbeddings(embedder.ModelName, vectors);
    }

    internal static string EmbeddingText(string title, string? heading, string content) =>
        heading is null ? $"{title}\n\n{content}" : $"{title} - {heading}\n\n{content}";
}
