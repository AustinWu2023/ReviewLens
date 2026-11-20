using ReviewLens.Application.Knowledge;
using ReviewLens.Application.Knowledge.ImportDocument;

namespace ReviewLens.Application.Reviews.CreateReview;

/// <summary>
/// 引用檢查：計算 AI 建議（訊息 + 改善建議）與它引用的官方片段之間的 bge-m3 cosine 相似度。
/// 相似度低於 <see cref="RelevanceThreshold"/> 的引用不採用，避免「引用了片段但內容無關」被當成官方規範支持。
/// </summary>
/// <param name="embedder">沒有設定 Ollama 時為 null，此時無法檢查，所有引用都不採用。</param>
public sealed class CitationVerifier(ITextEmbedder? embedder = null)
{
    /// <summary>
    /// 以 11 組中文建議與英文官方片段校正（2026-11-20）：相關配對 0.494～0.686、不相關配對 0.337～0.442，取兩者之間的 0.47。
    /// </summary>
    public const double RelevanceThreshold = 0.47;

    /// <summary>回傳 (建議索引, 片段代號) → 相似度；無法計算時回傳空的對照表。</summary>
    public async Task<IReadOnlyDictionary<(int Finding, string Label), double>> ScoreAsync(
        ReviewAdvice advice, IReadOnlyList<LabeledEvidence> evidence, CancellationToken cancellationToken)
    {
        var byLabel = evidence.ToDictionary(e => e.Label, StringComparer.OrdinalIgnoreCase);
        var pairs = advice.Findings
            .Take(ReviewAdviceValidator.MaxFindings)
            .SelectMany((f, i) => f.EvidenceLabels.Select(l => l.Trim()).Where(byLabel.ContainsKey).Distinct(StringComparer.OrdinalIgnoreCase).Select(l => (i, l)))
            .ToList();

        if (embedder is null || pairs.Count == 0)
        {
            return new Dictionary<(int, string), double>();
        }

        try
        {
            var findingIndexes = pairs.Select(p => p.i).Distinct().ToList();
            var labels = pairs.Select(p => p.l).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var texts = findingIndexes.Select(i => $"{advice.Findings[i].Message} {advice.Findings[i].Suggestion}")
                .Concat(labels.Select(l => byLabel[l].Hit).Select(h => ImportDocumentHandler.EmbeddingText(h.Title, h.Heading, h.Content)))
                .ToList();

            var vectors = await embedder.EmbedAsync(texts, cancellationToken);
            var findingVectors = findingIndexes.Select((index, n) => (index, n)).ToDictionary(x => x.index, x => vectors[x.n]);
            var labelVectors = labels.Select((label, n) => (label, n))
                .ToDictionary(x => x.label, x => vectors[findingIndexes.Count + x.n], StringComparer.OrdinalIgnoreCase);

            return pairs.ToDictionary(
                p => (p.i, byLabel[p.l].Label),
                p => CosineSimilarity(findingVectors[p.i].Span, labelVectors[p.l].Span));
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            return new Dictionary<(int, string), double>();
        }
    }

    public static double CosineSimilarity(ReadOnlySpan<float> a, ReadOnlySpan<float> b)
    {
        double dot = 0, normA = 0, normB = 0;
        for (var i = 0; i < a.Length; i++)
        {
            dot += a[i] * b[i];
            normA += a[i] * a[i];
            normB += b[i] * b[i];
        }

        return normA == 0 || normB == 0 ? 0 : dot / Math.Sqrt(normA * normB);
    }
}
