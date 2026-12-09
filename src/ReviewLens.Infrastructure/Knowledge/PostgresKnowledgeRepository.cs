using Microsoft.EntityFrameworkCore;
using Pgvector;
using ReviewLens.Application.Knowledge;
using ReviewLens.Domain.Knowledge;
using ReviewLens.Infrastructure.Database;

namespace ReviewLens.Infrastructure.Knowledge;

/// <summary>以 PostgreSQL 保存知識文件，切塊的向量存在 pgvector 欄位。</summary>
public sealed class PostgresKnowledgeRepository(ReviewLensDbContext db) : IKnowledgeRepository
{
    public Task<KnowledgeDocument?> FindBySourceKeyAsync(string sourceKey, CancellationToken cancellationToken) =>
        db.KnowledgeDocuments
            .Include(d => d.Chunks)
            .SingleOrDefaultAsync(d => d.SourceKey == sourceKey, cancellationToken);

    public async Task SaveAsync(KnowledgeDocument document, KnowledgeDocument? replaces, ChunkEmbeddings? embeddings, CancellationToken cancellationToken)
    {
        if (embeddings is not null && embeddings.Vectors.Count != document.Chunks.Count)
        {
            throw new ArgumentException($"向量數量 {embeddings.Vectors.Count} 與切塊數量 {document.Chunks.Count} 不一致。", nameof(embeddings));
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        // 先刪除舊版再新增，避免 source_key 唯一索引衝突。
        if (replaces is not null)
        {
            db.KnowledgeDocuments.Remove(replaces);
            await db.SaveChangesAsync(cancellationToken);
        }

        db.KnowledgeDocuments.Add(document);
        if (embeddings is not null)
        {
            for (var i = 0; i < document.Chunks.Count; i++)
            {
                var entry = db.Entry(document.Chunks[i]);
                entry.Property(KnowledgeChunkConfiguration.Embedding).CurrentValue = new Vector(embeddings.Vectors[i]);
                entry.Property(KnowledgeChunkConfiguration.EmbeddingModel).CurrentValue = embeddings.Model;
            }
        }

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }
}
