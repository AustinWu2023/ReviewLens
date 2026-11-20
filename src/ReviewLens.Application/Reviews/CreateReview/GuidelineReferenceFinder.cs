using ReviewLens.Application.Knowledge;
using ReviewLens.Domain.Knowledge;
using ReviewLens.Domain.Reviews;

namespace ReviewLens.Application.Reviews.CreateReview;

/// <summary>
/// 為診斷找出官方文件引用：先由規則編號（白名單的 ruleId）或規則本身指定的文件決定「哪幾份文件」，
/// 再在這些文件內檢索與診斷最相關的片段（計畫書 9：Metadata 篩選）。沒有對應文件的診斷不附引用。
/// </summary>
public sealed class GuidelineReferenceFinder(IKnowledgeRetriever retriever, IKnowledgeSourceCatalog catalog)
{
    /// <summary>依診斷編號查詢引用；同一個編號只查一次。查詢失敗（例如 Ollama 未啟動）時回傳空清單並計數。</summary>
    public async Task<GuidelineReferences> FindAsync(IReadOnlyList<CodeDiagnostic> diagnostics, CancellationToken cancellationToken)
    {
        var references = new Dictionary<string, IReadOnlyList<FindingReference>>(StringComparer.Ordinal);
        var failed = 0;

        foreach (var diagnostic in diagnostics.DistinctBy(d => d.Id))
        {
            var paths = diagnostic.GuidelinePaths
                .Concat(catalog.FindByRuleId(diagnostic.Id).Select(s => s.Path))
                .Distinct(StringComparer.Ordinal)
                .ToList();

            if (paths.Count == 0)
            {
                references[diagnostic.Id] = [];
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

                references[diagnostic.Id] = result.Hits
                    .Select(h => new FindingReference(
                        h.Heading is null ? h.Title : $"{h.Title} › {h.Heading}",
                        h.SourceUrl,
                        new KnowledgeChunkId(h.ChunkId)))
                    .ToList();
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                references[diagnostic.Id] = [];
                failed++;
            }
        }

        return new GuidelineReferences(references, failed);
    }
}

/// <summary>各診斷編號的引用。</summary>
/// <param name="ByDiagnosticId">診斷編號 → 引用。</param>
/// <param name="FailedLookups">查詢失敗的次數。</param>
public sealed record GuidelineReferences(IReadOnlyDictionary<string, IReadOnlyList<FindingReference>> ByDiagnosticId, int FailedLookups);
