using Microsoft.EntityFrameworkCore;
using Pgvector;
using Pgvector.EntityFrameworkCore;
using ReviewLens.Application.Knowledge;
using ReviewLens.Application.Knowledge.SearchKnowledge;
using ReviewLens.Domain.Knowledge;
using ReviewLens.Infrastructure.Database;

namespace ReviewLens.Infrastructure.Knowledge;

/// <summary>
/// PostgreSQL 知識庫檢索，支援三種策略（預設為 <see cref="DefaultStrategy"/>）：
/// <list type="bullet">
/// <item>Vector：查詢文字以 bge-m3 向量化，用 pgvector 的 cosine 距離排序；Score 為 cosine 相似度。</item>
/// <item>Keyword：PostgreSQL 全文檢索（英文斷詞，章節標題權重較高）；Score 為 ts_rank_cd。</item>
/// <item>Hybrid：兩者各取前幾名，以 Reciprocal Rank Fusion 合併；Score 為 RRF 分數。</item>
/// </list>
/// </summary>
public sealed class PostgresKnowledgeRetriever(ReviewLensDbContext db, ITextEmbedder embedder) : IKnowledgeRetriever
{
    /// <summary>
    /// 預設策略。以 datasets/retrieval-eval 的 26 題評估（2026-11-20，21 份文件；2026-11-23 加入第 22 份後結果相同）：
    /// Vector 的 Hit@1 為 92.3%、Hybrid 為 84.6%，Hit@5 兩者皆為 100%，因此預設使用 Vector。
    /// 文件數量增加後應重新執行 scripts/evaluate-retrieval.sh 比較。
    /// </summary>
    public const RetrievalStrategy DefaultStrategy = RetrievalStrategy.Vector;

    /// <summary>RRF 的平滑常數，常用值為 60。</summary>
    public const int RrfK = 60;

    /// <summary>
    /// 同一份文件最多回傳幾個片段（只指定一份文件時不限）。知識庫以規範條目切塊後，同一份文件的多條相似規範
    /// （例如方法、屬性、事件的命名都提到 noun／verb）會佔滿前幾名，擠掉其他相關文件。
    /// </summary>
    public const int MaxChunksPerDocument = 2;

    public async Task<SearchKnowledgeResult> SearchAsync(
        string query, int topK, RetrievalStrategy? strategy, KnowledgeSearchFilter? filter, CancellationToken cancellationToken)
    {
        var paths = filter?.SourcePaths?.ToArray();
        var mode = strategy ?? DefaultStrategy;
        var limitPerDocument = paths is { Length: 1 } ? int.MaxValue : MaxChunksPerDocument;
        var candidates = mode == RetrievalStrategy.Hybrid || limitPerDocument != int.MaxValue ? Math.Max(topK * 4, 20) : topK;

        var ranked = mode switch
        {
            RetrievalStrategy.Vector => await VectorSearchAsync(query, candidates, paths, cancellationToken),
            RetrievalStrategy.Keyword => await KeywordSearchAsync(query, candidates, paths, cancellationToken),
            _ => Fuse(
                await VectorSearchAsync(query, candidates, paths, cancellationToken),
                await KeywordSearchAsync(query, candidates, paths, cancellationToken)),
        };

        var hits = await LoadHitsAsync(ranked, cancellationToken);
        return new SearchKnowledgeResult(mode.ToString(), LimitPerDocument(hits, limitPerDocument).Take(topK).ToList());
    }

    private async Task<List<(KnowledgeChunkId Id, double Score)>> VectorSearchAsync(
        string query, int limit, string[]? paths, CancellationToken cancellationToken)
    {
        var queryVector = new Vector((await embedder.EmbedAsync([query], cancellationToken))[0]);

        var chunks = db.KnowledgeChunks.AsNoTracking();
        if (paths is not null)
        {
            var documentIds = db.KnowledgeDocuments.Where(d => d.SourcePath != null && paths.Contains(d.SourcePath)).Select(d => d.Id);
            chunks = chunks.Where(c => documentIds.Contains(c.DocumentId));
        }

        var rows = await chunks
            .Where(c => EF.Property<Vector?>(c, KnowledgeChunkConfiguration.Embedding) != null)
            .Select(c => new
            {
                c.Id,
                Distance = EF.Property<Vector>(c, KnowledgeChunkConfiguration.Embedding).CosineDistance(queryVector),
            })
            .OrderBy(x => x.Distance)
            .Take(limit)
            .ToListAsync(cancellationToken);

        return rows.Select(r => (r.Id, 1 - r.Distance)).ToList();
    }

    private async Task<List<(KnowledgeChunkId Id, double Score)>> KeywordSearchAsync(
        string query, int limit, string[]? paths, CancellationToken cancellationToken)
    {
        var tsQuery = KeywordQuery.ToTsQuery(query);
        if (tsQuery is null)
        {
            return [];
        }

        // 參數為 null 時 PostgreSQL 無法推斷型別，因此有無篩選分成兩個查詢。
        // 同分時依文件（source_key）與片段順序（chunk_index）排序；不用片段 Id，因為 Id 在匯入時隨機產生，
        // 重新匯入後同分片段的順序會改變，檢索評估就無法在其他環境重現。
        FormattableString sql;
        if (paths is null)
        {
            sql = $"""
                SELECT c.id AS chunk_id, ts_rank_cd(c.search_vector, q)::float8 AS rank
                FROM knowledge_chunks c
                JOIN knowledge_documents d ON d.id = c.document_id,
                     to_tsquery('english', {tsQuery}) q
                WHERE c.search_vector @@ q
                ORDER BY rank DESC, d.source_key, c.chunk_index
                LIMIT {limit}
                """;
        }
        else
        {
            sql = $"""
                SELECT c.id AS chunk_id, ts_rank_cd(c.search_vector, q)::float8 AS rank
                FROM knowledge_chunks c
                JOIN knowledge_documents d ON d.id = c.document_id,
                     to_tsquery('english', {tsQuery}) q
                WHERE c.search_vector @@ q AND d.source_path = ANY({paths})
                ORDER BY rank DESC, d.source_key, c.chunk_index
                LIMIT {limit}
                """;
        }

        var rows = await db.Database.SqlQuery<KeywordRow>(sql).ToListAsync(cancellationToken);

        return rows.Select(r => (new KnowledgeChunkId(r.ChunkId), r.Rank)).ToList();
    }

    /// <summary>依名次保留結果，同一份文件超過 <paramref name="limit"/> 個片段的略過。</summary>
    public static IEnumerable<KnowledgeSearchHit> LimitPerDocument(IEnumerable<KnowledgeSearchHit> hits, int limit)
    {
        var counts = new Dictionary<Guid, int>();
        foreach (var hit in hits)
        {
            var count = counts.GetValueOrDefault(hit.DocumentId);
            if (count < limit)
            {
                counts[hit.DocumentId] = count + 1;
                yield return hit;
            }
        }
    }

    /// <summary>Reciprocal Rank Fusion：每個結果的分數為各清單中 1 / (k + 名次) 的總和。</summary>
    public static List<(KnowledgeChunkId Id, double Score)> Fuse(params IReadOnlyList<(KnowledgeChunkId Id, double Score)>[] lists) =>
        lists
            .SelectMany(list => list.Select((item, index) => (item.Id, Score: 1.0 / (RrfK + index + 1))))
            .GroupBy(x => x.Id)
            .Select(g => (g.Key, g.Sum(x => x.Score)))
            .OrderByDescending(x => x.Item2)
            .ToList();

    private async Task<IReadOnlyList<KnowledgeSearchHit>> LoadHitsAsync(List<(KnowledgeChunkId Id, double Score)> ranked, CancellationToken cancellationToken)
    {
        if (ranked.Count == 0)
        {
            return [];
        }

        var ids = ranked.Select(r => r.Id).ToList();
        var rows = await db.KnowledgeChunks
            .AsNoTracking()
            .Where(c => ids.Contains(c.Id))
            .Join(db.KnowledgeDocuments, c => c.DocumentId, d => d.Id, (c, d) => new
            {
                c.Id,
                DocumentId = d.Id,
                d.Title,
                c.Heading,
                c.Content,
                d.SourceUrl,
                d.RuleId,
            })
            .ToDictionaryAsync(x => x.Id, cancellationToken);

        return ranked
            .Where(r => rows.ContainsKey(r.Id))
            .Select(r =>
            {
                var x = rows[r.Id];
                return new KnowledgeSearchHit(
                    x.Id.Value, x.DocumentId.Value, x.Title, x.Heading, x.Content,
                    x.SourceUrl.OriginalString, x.RuleId?.Value, Math.Round(r.Score, 4));
            })
            .ToList();
    }

    private sealed record KeywordRow(Guid ChunkId, double Rank);
}
