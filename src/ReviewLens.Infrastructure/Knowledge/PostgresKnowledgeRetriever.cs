using Microsoft.EntityFrameworkCore;
using Pgvector;
using Pgvector.EntityFrameworkCore;
using ReviewLens.Application.Knowledge;
using ReviewLens.Application.Knowledge.SearchKnowledge;
using ReviewLens.Domain.Knowledge;
using DomainStrength = ReviewLens.Domain.Knowledge.GuidelineStrength;
using GuidelineStrength = ReviewLens.Application.Knowledge.GuidelineStrength;
using GuidelineKind = ReviewLens.Application.Knowledge.GuidelineKind;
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
public sealed class PostgresKnowledgeRetriever(ReviewLensDbContext db, ITextEmbedder embedder) : IKnowledgeRetriever, IGuidelineSectionCatalog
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
        var mode = strategy ?? DefaultStrategy;
        var scope = await ResolveScopeAsync(filter, cancellationToken);
        if (scope.DocumentIds is { Count: 0 })
        {
            return new SearchKnowledgeResult(mode.ToString(), []);
        }

        var limitPerDocument = scope.DocumentIds is { Count: 1 } ? int.MaxValue : MaxChunksPerDocument;
        var candidates = mode == RetrievalStrategy.Hybrid || limitPerDocument != int.MaxValue ? Math.Max(topK * 4, 20) : topK;

        var ranked = mode switch
        {
            RetrievalStrategy.Vector => await VectorSearchAsync(query, candidates, scope, cancellationToken),
            RetrievalStrategy.Keyword => await KeywordSearchAsync(query, candidates, scope, cancellationToken),
            _ => Fuse(
                await VectorSearchAsync(query, candidates, scope, cancellationToken),
                await KeywordSearchAsync(query, candidates, scope, cancellationToken)),
        };

        var hits = await LoadHitsAsync(ranked, cancellationToken);
        return new SearchKnowledgeResult(mode.ToString(), LimitPerDocument(hits, limitPerDocument).Take(topK).ToList());
    }

    public async Task<IReadOnlyList<GuidelineSection>> ListSectionsAsync(KnowledgeSearchFilter? filter, CancellationToken cancellationToken)
    {
        var documents = (await db.KnowledgeDocuments
                .AsNoTracking()
                .Select(d => new { d.Id, d.SourcePath, d.Title, d.Category, d.RuleId, d.Kind, d.TargetFramework })
                .ToListAsync(cancellationToken))
            .Where(d => d.SourcePath is not null &&
                        (filter is null || filter.MatchesDocument(d.SourcePath, d.Category, d.RuleId?.Value, KnowledgeMetadataMapper.ToKind(d.Kind), d.TargetFramework)))
            .ToDictionary(d => d.Id);
        var ids = documents.Keys.ToList();

        var headings = await db.KnowledgeChunks
            .AsNoTracking()
            .Where(c => ids.Contains(c.DocumentId) && c.Heading != null)
            .Select(c => new { c.DocumentId, c.ChunkIndex, c.Heading })
            .ToListAsync(cancellationToken);

        return headings
            .OrderBy(h => documents[h.DocumentId].SourcePath, StringComparer.Ordinal)
            .ThenBy(h => h.ChunkIndex)
            .Select(h => new GuidelineSection(documents[h.DocumentId].SourcePath!, documents[h.DocumentId].Title, h.Heading!))
            .Distinct()
            .ToList();
    }

    /// <summary>
    /// 把篩選條件轉成檢索範圍。文件層級的條件（路徑、分類、規則編號、規則類型、目標框架）先在 C# 判斷：
    /// 知識庫只有數十份文件，一次讀出 metadata 比組合 SQL 簡單，目標框架的版本比較也不容易用 SQL 表達。
    /// </summary>
    private async Task<SearchScope> ResolveScopeAsync(KnowledgeSearchFilter? filter, CancellationToken cancellationToken)
    {
        var strengths = filter?.Strengths?.Select(KnowledgeMetadataMapper.ToDomain).ToList();
        if (filter is null || !filter.HasDocumentConditions)
        {
            return new SearchScope(null, strengths);
        }

        var documents = await db.KnowledgeDocuments
            .AsNoTracking()
            .Select(d => new { d.Id, d.SourcePath, d.Category, d.RuleId, d.Kind, d.TargetFramework })
            .ToListAsync(cancellationToken);

        var ids = documents
            .Where(d => filter.MatchesDocument(d.SourcePath, d.Category, d.RuleId?.Value, KnowledgeMetadataMapper.ToKind(d.Kind), d.TargetFramework))
            .Select(d => d.Id)
            .ToList();
        return new SearchScope(ids, strengths);
    }

    private async Task<List<(KnowledgeChunkId Id, double Score)>> VectorSearchAsync(
        string query, int limit, SearchScope scope, CancellationToken cancellationToken)
    {
        var queryVector = new Vector((await embedder.EmbedAsync([query], cancellationToken))[0]);

        var chunks = db.KnowledgeChunks.AsNoTracking();
        if (scope.DocumentIds is { } documentIds)
        {
            chunks = chunks.Where(c => documentIds.Contains(c.DocumentId));
        }

        if (scope.Strengths is { } strengths)
        {
            var allowed = strengths.Select(s => (DomainStrength?)s).ToList();
            chunks = chunks.Where(c => allowed.Contains(c.Strength));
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
        string query, int limit, SearchScope scope, CancellationToken cancellationToken)
    {
        var tsQuery = KeywordQuery.ToTsQuery(query);
        if (tsQuery is null)
        {
            return [];
        }

        // 參數為 null 時 PostgreSQL 無法推斷型別，因此不篩選時傳 false 與空陣列，而不是 null。
        // 同分時依文件（source_key）與片段順序（chunk_index）排序；不用片段 Id，因為 Id 在匯入時隨機產生，
        // 重新匯入後同分片段的順序會改變，檢索評估就無法在其他環境重現。
        var byDocument = scope.DocumentIds is not null;
        var documentIds = scope.DocumentIds?.Select(id => id.Value).ToArray() ?? [];
        var byStrength = scope.Strengths is not null;
        var strengths = scope.Strengths?.Select(s => s.ToString()).ToArray() ?? [];
        FormattableString sql = $"""
            SELECT c.id AS chunk_id, ts_rank_cd(c.search_vector, q)::float8 AS rank
            FROM knowledge_chunks c
            JOIN knowledge_documents d ON d.id = c.document_id,
                 to_tsquery('english', {tsQuery}) q
            WHERE c.search_vector @@ q
              AND (NOT {byDocument} OR c.document_id = ANY({documentIds}))
              AND (NOT {byStrength} OR c.strength = ANY({strengths}))
            ORDER BY rank DESC, d.source_key, c.chunk_index
            LIMIT {limit}
            """;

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
                c.Strength,
                d.SourceUrl,
                d.RuleId,
                d.Category,
                d.Kind,
                d.TargetFramework,
            })
            .ToDictionaryAsync(x => x.Id, cancellationToken);

        return ranked
            .Where(r => rows.ContainsKey(r.Id))
            .Select(r =>
            {
                var x = rows[r.Id];
                return new KnowledgeSearchHit(
                    x.Id.Value, x.DocumentId.Value, x.Title, x.Heading, x.Content,
                    x.SourceUrl.OriginalString, x.RuleId?.Value, Math.Round(r.Score, 4),
                    x.Category, KnowledgeMetadataMapper.ToKind(x.Kind), KnowledgeMetadataMapper.ToStrength(x.Strength), x.TargetFramework);
            })
            .ToList();
    }

    private sealed record KeywordRow(Guid ChunkId, double Rank);

    /// <summary>檢索範圍：DocumentIds 為 null 表示不限文件；Strengths 為 null 表示不限規範強度。</summary>
    private sealed record SearchScope(IReadOnlyList<KnowledgeDocumentId>? DocumentIds, IReadOnlyList<DomainStrength>? Strengths);
}
