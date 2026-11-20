using Microsoft.EntityFrameworkCore;
using Pgvector;
using Pgvector.EntityFrameworkCore;
using ReviewLens.Application.Knowledge;
using ReviewLens.Infrastructure.Database;

namespace ReviewLens.Infrastructure.Knowledge;

/// <summary>把查詢文字向量化後，以 pgvector 的 cosine 距離找出最相近的切塊。</summary>
public sealed class PgVectorKnowledgeRetriever(ReviewLensDbContext db, ITextEmbedder embedder) : IKnowledgeRetriever
{
    public string Mode => "PgVector";

    public async Task<IReadOnlyList<KnowledgeSearchHit>> SearchAsync(string query, int topK, CancellationToken cancellationToken)
    {
        var queryVector = new Vector((await embedder.EmbedAsync([query], cancellationToken))[0]);

        var rows = await db.KnowledgeChunks
            .AsNoTracking()
            .Where(c => EF.Property<Vector?>(c, KnowledgeChunkConfiguration.Embedding) != null)
            .Join(db.KnowledgeDocuments, c => c.DocumentId, d => d.Id, (c, d) => new
            {
                ChunkId = c.Id,
                DocumentId = d.Id,
                d.Title,
                c.Heading,
                c.Content,
                d.SourceUrl,
                d.RuleId,
                Distance = EF.Property<Vector>(c, KnowledgeChunkConfiguration.Embedding).CosineDistance(queryVector),
            })
            .OrderBy(x => x.Distance)
            .Take(topK)
            .ToListAsync(cancellationToken);

        return rows
            .Select(x => new KnowledgeSearchHit(
                x.ChunkId.Value,
                x.DocumentId.Value,
                x.Title,
                x.Heading,
                x.Content,
                x.SourceUrl.OriginalString,
                x.RuleId?.Value,
                Math.Round(1 - x.Distance, 4)))
            .ToList();
    }
}
