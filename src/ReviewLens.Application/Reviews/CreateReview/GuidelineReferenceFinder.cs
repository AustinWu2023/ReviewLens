using ReviewLens.Application.Knowledge;
using ReviewLens.Domain.Knowledge;
using ReviewLens.Domain.Reviews;

namespace ReviewLens.Application.Reviews.CreateReview;

/// <summary>
/// 為 Review 找出官方文件片段：
/// <list type="bullet">
/// <item>診斷的引用：先由規則編號（白名單的 ruleId）或規則本身指定的文件決定「哪幾份文件」，再在這些文件內檢索最相關的片段（Metadata 篩選）。</item>
/// <item>給 LLM 的額外參考：以程式碼內容檢索相關規範。</item>
/// </list>
/// 查詢失敗（例如 Ollama 未啟動）時不讓 Review 失敗，只計數。
/// </summary>
public sealed class GuidelineReferenceFinder(IKnowledgeRetriever retriever, IKnowledgeSourceCatalog catalog)
{
    /// <summary>以程式碼檢索時只取前段，避免超過 Embedding 模型的長度上限。</summary>
    public const int MaxCodeQueryLength = 1500;

    /// <summary>依診斷編號查詢引用；同一個編號只查一次。</summary>
    public async Task<GuidelineReferences> FindAsync(IReadOnlyList<CodeDiagnostic> diagnostics, CancellationToken cancellationToken)
    {
        var hits = new Dictionary<string, IReadOnlyList<KnowledgeSearchHit>>(StringComparer.Ordinal);
        var failed = 0;

        foreach (var diagnostic in diagnostics.DistinctBy(d => d.Id))
        {
            var paths = diagnostic.GuidelinePaths
                .Concat(catalog.FindByRuleId(diagnostic.Id).Select(s => s.Path))
                .Distinct(StringComparer.Ordinal)
                .ToList();

            if (paths.Count == 0)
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
                    new KnowledgeSearchFilter(SourcePaths: paths),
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

    /// <summary>以程式碼內容檢索相關規範片段，作為 LLM 的額外參考；失敗時回傳空清單。</summary>
    public async Task<IReadOnlyList<KnowledgeSearchHit>> FindRelatedAsync(string code, int topK, CancellationToken cancellationToken)
    {
        try
        {
            var query = code.Length <= MaxCodeQueryLength ? code : code[..MaxCodeQueryLength];
            return (await retriever.SearchAsync(query, topK, strategy: null, filter: null, cancellationToken)).Hits;
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            return [];
        }
    }

    public static FindingReference ToReference(KnowledgeSearchHit hit) => new(
        hit.Heading is null ? hit.Title : $"{hit.Title} › {hit.Heading}",
        hit.SourceUrl,
        new KnowledgeChunkId(hit.ChunkId));
}

/// <summary>各診斷編號找到的官方文件片段。</summary>
/// <param name="ByDiagnosticId">診斷編號 → 片段。</param>
/// <param name="FailedLookups">查詢失敗的次數。</param>
public sealed record GuidelineReferences(IReadOnlyDictionary<string, IReadOnlyList<KnowledgeSearchHit>> ByDiagnosticId, int FailedLookups)
{
    public IReadOnlyList<FindingReference> ReferencesFor(string diagnosticId) =>
        ByDiagnosticId.TryGetValue(diagnosticId, out var hits) ? hits.Select(GuidelineReferenceFinder.ToReference).ToList() : [];
}
