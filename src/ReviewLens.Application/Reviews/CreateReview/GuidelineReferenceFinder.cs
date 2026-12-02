using System.Text.RegularExpressions;
using ReviewLens.Application.Knowledge;
using KnowledgeChunkId = ReviewLens.Domain.Knowledge.KnowledgeChunkId;
using ReviewLens.Domain.Reviews;

namespace ReviewLens.Application.Reviews.CreateReview;

/// <summary>
/// 為 Review 找出官方文件片段：
/// <list type="bullet">
/// <item>診斷的引用：規則本身指定文件時（ReviewLens 規則）在那些文件內檢索；CA／IDE 規則則在知識庫中規則編號相同的規則頁內檢索（Metadata 篩選）。</item>
/// <item>給 LLM 的額外參考：依程式碼結構產生規範查詢（<see cref="IGuidelineQueryBuilder"/>），各查一次後以 RRF 合併；
/// 沒有可辨識的結構時，才以程式碼內容檢索。只在官方建議與程式碼風格文件內檢索，不含 Analyzer 規則頁：
/// 那些規則由分析器檢查，引用已隨診斷提供，放進額外參考只會佔掉其他規範的名額。
/// 指定目標框架時，排除最低適用版本比它新的文件（例如 net8.0 不參考 HybridCache）。</item>
/// </list>
/// 查詢失敗（例如 Ollama 未啟動）時不讓 Review 失敗，只計數。
/// </summary>
public sealed partial class GuidelineReferenceFinder(
    IKnowledgeRetriever retriever,
    IGuidelineQueryBuilder? queryBuilder = null)
{
    /// <summary>額外參考的檢索範圍：Analyzer 規則頁的引用已隨診斷提供。</summary>
    public static readonly IReadOnlyList<GuidelineKind> RelatedKinds = [GuidelineKind.DesignGuideline, GuidelineKind.CodingStyle];

    /// <summary>以程式碼檢索時只取前段，避免超過 Embedding 模型的長度上限。</summary>
    public const int MaxCodeQueryLength = 1500;

    /// <summary>規範查詢的數量上限（每個查詢都要一次 Embedding 與檢索）。</summary>
    public const int MaxGuidelineQueries = 10;

    /// <summary>
    /// 每個規範查詢只取第一名：查詢文字就是一條規範的原句，第一名即為那一條；
    /// 取第二名會把相鄰但不適用的條目送給模型（例如一般列舉收到「[Flags] 列舉用複數」），增加誤報。
    /// </summary>
    public const int HitsPerGuidelineQuery = 1;

    /// <summary>同一章節最多保留幾個片段：知識庫以規範條目切塊，同一章節的不同條目是不同的規範，但不讓單一章節佔滿名額。</summary>
    public const int MaxHitsPerSection = 2;

    /// <summary>Reciprocal Rank Fusion 的常數（與 Hybrid 檢索相同的慣用值）。</summary>
    public const int RrfK = 60;

    /// <summary>依診斷編號查詢引用；同一個編號只查一次。</summary>
    public async Task<GuidelineReferences> FindAsync(IReadOnlyList<CodeDiagnostic> diagnostics, CancellationToken cancellationToken)
    {
        var hits = new Dictionary<string, IReadOnlyList<KnowledgeSearchHit>>(StringComparer.Ordinal);
        var failed = 0;

        foreach (var diagnostic in diagnostics.DistinctBy(d => d.Id))
        {
            var filter = FilterFor(diagnostic);
            if (filter is null)
            {
                hits[diagnostic.Id] = [];
                continue;
            }

            try
            {
                var result = await retriever.SearchAsync(
                    $"{diagnostic.Id} {diagnostic.Title}. {diagnostic.Message}",
                    topK: 1,
                    strategy: null,
                    filter,
                    cancellationToken);
                hits[diagnostic.Id] = result.Hits;
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                hits[diagnostic.Id] = [];
                failed++;
            }
        }

        return new GuidelineReferences(hits, failed);
    }

    /// <summary>
    /// 診斷引用的檢索範圍：規則本身指定的文件優先；否則以規則編號找規則頁。
    /// 編譯器錯誤（CSxxxx）等不是 CA／IDE 格式的編號沒有規則頁，回傳 null 表示不檢索。
    /// </summary>
    internal static KnowledgeSearchFilter? FilterFor(CodeDiagnostic diagnostic) =>
        diagnostic.GuidelinePaths.Count > 0 ? new KnowledgeSearchFilter(SourcePaths: diagnostic.GuidelinePaths.Distinct(StringComparer.Ordinal).ToList())
        : AnalyzerRuleId().IsMatch(diagnostic.Id) ? new KnowledgeSearchFilter(RuleIds: [diagnostic.Id])
        : null;

    /// <summary>檢索與程式碼相關的規範片段，作為 LLM 的額外參考；同一章節最多保留 2 個片段；失敗時回傳空清單。</summary>
    /// <param name="targetFramework">Review 的目標框架；null 時不依版本排除文件。</param>
    public async Task<IReadOnlyList<KnowledgeSearchHit>> FindRelatedAsync(
        string code, int topK, string? targetFramework, CancellationToken cancellationToken)
    {
        try
        {
            var filter = new KnowledgeSearchFilter(Kinds: RelatedKinds, TargetFramework: targetFramework);
            var queries = queryBuilder?.BuildQueries(code).Take(MaxGuidelineQueries).ToList() ?? [];
            if (queries.Count == 0)
            {
                var query = code.Length <= MaxCodeQueryLength ? code : code[..MaxCodeQueryLength];
                var hits = (await retriever.SearchAsync(query, topK * 2, strategy: null, filter, cancellationToken)).Hits;
                return DistinctSections(hits).Take(topK).ToList();
            }

            var rankings = new List<IReadOnlyList<KnowledgeSearchHit>>();
            foreach (var query in queries)
            {
                rankings.Add((await retriever.SearchAsync(query, HitsPerGuidelineQuery, strategy: null, filter, cancellationToken)).Hits);
            }

            return DistinctSections(Fuse(rankings)).Take(topK).ToList();
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            return [];
        }
    }

    /// <summary>以 Reciprocal Rank Fusion 合併多個查詢的結果；分數相同時，先產生的查詢（優先順序較高）在前。</summary>
    internal static IEnumerable<KnowledgeSearchHit> Fuse(IReadOnlyList<IReadOnlyList<KnowledgeSearchHit>> rankings) =>
        rankings
            .SelectMany((hits, queryIndex) => hits.Select((hit, rank) => (Hit: hit, Score: 1.0 / (RrfK + rank + 1), queryIndex, rank)))
            .GroupBy(x => x.Hit.ChunkId)
            .Select(g => (g.First().Hit, Score: g.Sum(x => x.Score), First: g.Min(x => (x.rank, x.queryIndex))))
            .OrderByDescending(x => x.Score)
            .ThenBy(x => x.First)
            .Select(x => x.Hit);

    /// <summary>同一份文件的同一個章節最多保留 <see cref="MaxHitsPerSection"/> 個片段，避免單一章節佔用名額。</summary>
    internal static IEnumerable<KnowledgeSearchHit> DistinctSections(IEnumerable<KnowledgeSearchHit> hits)
    {
        var counts = new Dictionary<(Guid, string?), int>();
        foreach (var hit in hits.DistinctBy(h => h.ChunkId))
        {
            var key = (hit.DocumentId, hit.Heading);
            var count = counts.GetValueOrDefault(key);
            if (count < MaxHitsPerSection)
            {
                counts[key] = count + 1;
                yield return hit;
            }
        }
    }

    public static FindingReference ToReference(KnowledgeSearchHit hit) => new(
        hit.Heading is null ? hit.Title : $"{hit.Title} › {hit.Heading}",
        hit.SourceUrl,
        new KnowledgeChunkId(hit.ChunkId));

    [GeneratedRegex(@"^(CA|IDE)\d{4}$")]
    private static partial Regex AnalyzerRuleId();
}

/// <summary>各診斷編號找到的官方文件片段。</summary>
/// <param name="ByDiagnosticId">診斷編號 → 片段。</param>
/// <param name="FailedLookups">查詢失敗的次數。</param>
public sealed record GuidelineReferences(IReadOnlyDictionary<string, IReadOnlyList<KnowledgeSearchHit>> ByDiagnosticId, int FailedLookups)
{
    public IReadOnlyList<FindingReference> ReferencesFor(string diagnosticId) =>
        ByDiagnosticId.TryGetValue(diagnosticId, out var hits) ? hits.Select(GuidelineReferenceFinder.ToReference).ToList() : [];
}
