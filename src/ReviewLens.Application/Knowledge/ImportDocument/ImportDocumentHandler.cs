using ReviewLens.Domain.Common;
using ReviewLens.Domain.Knowledge;

namespace ReviewLens.Application.Knowledge.ImportDocument;

/// <summary>Use case：匯入官方 Markdown 文件到知識庫。</summary>
/// <param name="embedder">沒有設定 Ollama 時為 null，此時只保存文字，不產生向量。</param>
public sealed class ImportDocumentHandler(
    IKnowledgeRepository repository,
    IDocumentChunker chunker,
    IKnowledgeSourceCatalog catalog,
    TimeProvider timeProvider,
    ITextEmbedder? embedder = null)
{
    public async Task<ImportDocumentResult> HandleAsync(ImportDocumentCommand command, CancellationToken cancellationToken)
    {
        EnsureAllowed(command);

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

        // 以 SourceKey（路徑優先）判斷是否為同一份文件；版本不同但內容相同、且切塊結果相同時視為未變更。
        // 切塊方式改變時（例如改以規範條目切塊），內容相同也要重新切塊並產生向量。
        var chunks = chunker.Chunk(command.Content);
        var existing = await repository.FindBySourceKeyAsync(document.SourceKey, cancellationToken);
        if (existing is not null && existing.ContentHash == hash && SameChunks(existing, chunks))
        {
            return new ImportDocumentResult(existing.Id.Value, ImportOutcome.Unchanged, existing.Chunks.Count, hash.Value);
        }

        foreach (var chunk in chunks)
        {
            document.AddChunk(chunk.Heading, chunk.Content);
        }

        var embeddings = await EmbedChunksAsync(document, cancellationToken);
        await repository.SaveAsync(document, existing, embeddings, cancellationToken);

        var outcome = existing is null ? ImportOutcome.Imported : ImportOutcome.Updated;
        return new ImportDocumentResult(document.Id.Value, outcome, document.Chunks.Count, hash.Value);
    }

    private static bool SameChunks(KnowledgeDocument existing, IReadOnlyList<DocumentChunk> chunks) =>
        existing.Chunks.Count == chunks.Count &&
        existing.Chunks.OrderBy(c => c.ChunkIndex).Zip(chunks).All(pair => pair.First.Heading == pair.Second.Heading && pair.First.Content == pair.Second.Content);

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

    /// <summary>只接受白名單內的文件，且引用網址必須與白名單記錄一致（計畫書 6.4）。</summary>
    private void EnsureAllowed(ImportDocumentCommand command)
    {
        var source = catalog.Find(command.SourcePath)
            ?? throw new KnowledgeSourceNotAllowedException(
                nameof(command.SourcePath), $"{command.SourcePath} 不在白名單內（datasets/microsoft-docs/sources.json）。");

        if (!string.Equals(source.LearnUrl, command.SourceUrl, StringComparison.OrdinalIgnoreCase))
        {
            throw new KnowledgeSourceNotAllowedException(
                nameof(command.SourceUrl), $"sourceUrl 必須是白名單記錄的網址：{source.LearnUrl}");
        }
    }

    internal static string EmbeddingText(string title, string? heading, string content) =>
        heading is null ? $"{title}\n\n{content}" : $"{title} - {heading}\n\n{content}";
}
