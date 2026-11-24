using System.Text.RegularExpressions;
using ReviewLens.Domain.Reviews;
using DomainEvidence = ReviewLens.Domain.Reviews.EvidenceLevel;
using DomainSeverity = ReviewLens.Domain.Reviews.FindingSeverity;

namespace ReviewLens.Application.Reviews.CreateReview;

/// <summary>
/// 驗證 LLM 回應後才放進 Review（計畫書 9 步驟 8～9）：
/// <list type="bullet">
/// <item>行號必須在程式碼範圍內，否則捨棄。</item>
/// <item>引用的文件代號必須是實際提供的片段；不存在的代號視為捏造，不採用。</item>
/// <item>引用的片段與建議內容的相似度必須達到 <see cref="CitationVerifier.RelevanceThreshold"/>，否則不採用。</item>
/// <item>有有效引用的建議為 GuidelineSupported，沒有的為 NeedsHumanReview。</item>
/// <item>AI 建議最高只到 Warning（官方建議不等於編譯錯誤）。</item>
/// <item>與 Roslyn 診斷重複的建議捨棄：行號與 Roslyn 診斷重疊（該行已由 Roslyn 確認）或訊息相同。</item>
/// <item>命名大小寫（PascalCase、camelCase 等）由 RL1001～RL1006 確定性檢查：AI 提出的大小寫問題沒有與 Roslyn 診斷重疊，
/// 代表識別碼已通過規則，視為錯誤說法而捨棄。只限大小寫；縮寫、動詞、複數、前綴等需要語意判斷的命名問題仍由 AI 提出。</item>
/// <item>附有規範原文（<see cref="AdvisedFinding.Quote"/>）的問題，原文必須出現在引用的官方片段中（容許 Markdown 連結與標點的差異），否則捨棄。</item>
/// </list>
/// </summary>
public static partial class ReviewAdviceValidator
{
    /// <summary>規範原文與片段比對時，原文的單字至少要有這個比例出現在片段中。</summary>
    public const double QuoteWordCoverage = 0.8;

    /// <summary>規範原文至少要有幾個單字，避免只引用一兩個字就通過。</summary>
    public const int MinQuoteWords = 4;

    public const int MaxFindings = 10;
    public const int MaxCategoryLength = 50;
    public const int MaxMessageLength = 1000;
    public const int MaxSuggestionLength = 2000;
    public const string DefaultCategory = "AI 建議";

    /// <summary>判斷 AI 問題是否在談命名大小寫的用語（比對時不分大小寫）。</summary>
    private static readonly string[] CasingTerms =
    [
        "pascalcase", "pascal case", "pascal casing", "camelcase", "camel case", "camel casing",
        "駝峰", "駝式", "駱駝式", "帕斯卡", "大小寫", "大寫開頭", "小寫開頭", "首字母大寫", "首字母小寫", "首字大寫", "首字小寫",
    ];

    public static ValidatedAdvice Validate(
        ReviewAdvice advice,
        ReviewAdviceRequest request,
        IReadOnlyList<ReviewFinding> roslynFindings,
        IReadOnlyDictionary<(int Finding, string Label), double> citationScores)
    {
        var lineCount = request.Code.ReplaceLineEndings("\n").Split('\n').Length;
        var evidence = request.Evidence.ToDictionary(e => e.Label, StringComparer.OrdinalIgnoreCase);
        var diagnostics = request.Diagnostics.ToDictionary(d => d.Label, StringComparer.OrdinalIgnoreCase);

        var suggestions = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var suggestion in advice.DiagnosticSuggestions)
        {
            if (diagnostics.ContainsKey(suggestion.DiagnosticLabel.Trim()) && Clean(suggestion.Suggestion, MaxSuggestionLength) is { } text)
            {
                suggestions.TryAdd(diagnostics[suggestion.DiagnosticLabel.Trim()].Label, text);
            }
        }

        var findings = new List<ReviewFinding>();
        int invalidLines = 0, invalidEvidence = 0, irrelevantEvidence = 0, duplicates = 0, namingCasing = 0, invalidQuotes = 0;

        foreach (var (item, index) in advice.Findings.Take(MaxFindings).Select((f, i) => (f, i)))
        {
            var message = Clean(item.Message, MaxMessageLength);
            if (message is null)
            {
                continue;
            }

            if (item.StartLine < 1 || item.EndLine < item.StartLine || item.EndLine > lineCount)
            {
                invalidLines++;
                continue;
            }

            if (DuplicatesRoslyn(item, message, roslynFindings))
            {
                duplicates++;
                continue;
            }

            if (IsAboutNamingCasing(item, message))
            {
                namingCasing++;
                continue;
            }

            var labels = item.EvidenceLabels.Select(l => l.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var existing = labels.Where(evidence.ContainsKey).Select(l => evidence[l]).ToList();

            if (item.Quote is not null && !existing.Any(e => QuoteAppearsIn(item.Quote, e.Hit.Content)))
            {
                invalidQuotes++;
                continue;
            }

            invalidEvidence += labels.Count - existing.Count;

            var relevant = existing
                .Where(e => citationScores.TryGetValue((index, e.Label), out var score) && score >= CitationVerifier.RelevanceThreshold)
                .ToList();
            irrelevantEvidence += existing.Count - relevant.Count;

            var references = relevant.Select(e => GuidelineReferenceFinder.ToReference(e.Hit)).ToList();

            findings.Add(new ReviewFinding(
                new LineRange(item.StartLine, item.EndLine),
                ToSeverity(item.Severity),
                Clean(item.Category, MaxCategoryLength) ?? DefaultCategory,
                message,
                Clean(item.Suggestion, MaxSuggestionLength),
                diagnosticId: null,
                references.Count > 0 ? DomainEvidence.GuidelineSupported : DomainEvidence.NeedsHumanReview,
                references));
        }

        return new ValidatedAdvice(suggestions,
            findings,
            new AdviceRejections(invalidLines, invalidEvidence, irrelevantEvidence, duplicates, namingCasing, invalidQuotes));
    }

    /// <summary>AI 建議最高 Warning；無法辨識的嚴重程度視為 Info。</summary>
    public static DomainSeverity ToSeverity(string severity) => severity.Trim().ToLowerInvariant() switch
    {
        "error" or "warning" => DomainSeverity.Warning,
        _ => DomainSeverity.Info,
    };

    /// <summary>
    /// 視為重複 Roslyn 診斷：行號與任一 Roslyn 診斷重疊（小模型常把診斷換句話說再提一次，該行已由 Roslyn 確認），
    /// 或訊息與診斷訊息相同、互相包含。
    /// </summary>
    private static bool DuplicatesRoslyn(AdvisedFinding item, string message, IReadOnlyList<ReviewFinding> roslynFindings) =>
        roslynFindings.Any(r =>
            (r.Lines.Start <= item.EndLine && item.StartLine <= r.Lines.End) ||
            message.Contains(r.Message, StringComparison.OrdinalIgnoreCase) ||
            r.Message.Contains(message, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// 規範原文是否出現在片段中。片段是 Markdown（連結、xref、反引號），模型引用的是讀起來的文字，
    /// 因此以單字比對：原文至少 <see cref="MinQuoteWords"/> 個單字，且 <see cref="QuoteWordCoverage"/> 以上出現在片段中。
    /// </summary>
    public static bool QuoteAppearsIn(string quote, string content)
    {
        var quoteWords = Word().Matches(quote.ToLowerInvariant()).Select(m => m.Value).ToList();
        if (quoteWords.Count < MinQuoteWords)
        {
            return false;
        }

        var contentWords = Word().Matches(content.ToLowerInvariant()).Select(m => m.Value).ToHashSet(StringComparer.Ordinal);
        return quoteWords.Count(contentWords.Contains) >= quoteWords.Count * QuoteWordCoverage;
    }

    [GeneratedRegex("[a-z0-9]+")]
    private static partial Regex Word();

    private static bool IsAboutNamingCasing(AdvisedFinding item, string message)
    {
        var text = $"{item.Category} {message} {item.Suggestion}";
        return CasingTerms.Any(term => text.Contains(term, StringComparison.OrdinalIgnoreCase));
    }

    private static string? Clean(string? text, int maxLength)
    {
        var trimmed = text?.Trim();
        return string.IsNullOrEmpty(trimmed) ? null : trimmed.Length <= maxLength ? trimmed : trimmed[..maxLength];
    }
}

/// <summary>驗證後的建議。</summary>
/// <param name="SuggestionsByDiagnosticLabel">診斷代號 → 改善建議。</param>
/// <param name="Findings">通過驗證的 AI 建議。</param>
/// <param name="Rejections">被捨棄的數量。</param>
public sealed record ValidatedAdvice(
    IReadOnlyDictionary<string, string> SuggestionsByDiagnosticLabel,
    IReadOnlyList<ReviewFinding> Findings,
    AdviceRejections Rejections);

/// <param name="InvalidLines">行號超出範圍的建議。</param>
/// <param name="InvalidEvidence">引用了不存在的文件代號。</param>
/// <param name="IrrelevantEvidence">引用的片段與建議內容無關（相似度不足）。</param>
/// <param name="Duplicates">與 Roslyn 診斷重複的建議。</param>
/// <param name="NamingCasing">命名大小寫的問題（已由 Roslyn 命名規則確認識別碼沒有問題）。</param>
/// <param name="InvalidQuotes">引用的規範原文不在官方片段中。</param>
public sealed record AdviceRejections(
    int InvalidLines, int InvalidEvidence, int IrrelevantEvidence, int Duplicates, int NamingCasing = 0, int InvalidQuotes = 0)
{
    public int RejectedFindings => InvalidLines + Duplicates + NamingCasing + InvalidQuotes;
}
