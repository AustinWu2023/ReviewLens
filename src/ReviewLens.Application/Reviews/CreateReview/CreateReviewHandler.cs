using ReviewLens.Application.Knowledge;
using ReviewLens.Domain.Common;
using ReviewLens.Domain.Reviews;
using DomainEvidence = ReviewLens.Domain.Reviews.EvidenceLevel;
using DomainSeverity = ReviewLens.Domain.Reviews.FindingSeverity;

namespace ReviewLens.Application.Reviews.CreateReview;

/// <summary>
/// Use case：提交 C# 原始碼並產生 Review（計畫書 9）。
/// <list type="number">
/// <item>Roslyn 靜態分析 → RoslynConfirmed Finding，附官方文件引用。</item>
/// <item>規則已提供修正方式的診斷（例如 RL2003：var 改為明確型別）直接採用，不交給模型。</item>
/// <item>有設定 LLM 時，把程式碼、其餘診斷與官方片段交給模型，取得改善建議與額外建議；驗證後才採用。</item>
/// </list>
/// 指定異動行時，Roslyn 仍分析整個檔案（需要完整的語意），但只保留與異動行重疊的診斷，
/// 官方引用查詢與 LLM 也只處理這些診斷。
/// 原始程式碼只用於分析，不保存也不執行。LLM 失敗時仍回傳 Roslyn 的結果。
/// </summary>
/// <param name="advisor">沒有設定 Ollama 時為 null，此時不提供 AI 建議。</param>
public sealed class CreateReviewHandler(
    IReviewRepository repository,
    ICodeAnalyzer analyzer,
    GuidelineReferenceFinder referenceFinder,
    CitationVerifier citationVerifier,
    TimeProvider timeProvider,
    IReviewAdvisor? advisor = null,
    ISuggestionCodeVerifier? codeVerifier = null)
{
    /// <summary>預設的程式碼長度上限：超過這個長度不送給 LLM（context 長度有限）。實際上限由 <see cref="IReviewAdvisor.MaxCodeLength"/> 決定。</summary>
    public const int MaxCodeLengthForAdvice = 24000;

    /// <summary>給 LLM 的官方片段上限（含診斷引用），不含 LLM 挑選的片段。</summary>
    public const int MaxEvidence = 6;

    /// <summary>
    /// 開啟 AI 額外問題時，另外加上 LLM 挑選的片段數（<see cref="GuidelineReferenceFinder.SelectAsync"/>）。
    /// 加在後面而不取代規則查詢的片段：原型實驗中取代會擠掉原本命中的命名規範。
    /// </summary>
    public const int MaxSelectedEvidence = 2;

    public Task<ReviewDetails> HandleAsync(CreateReviewCommand command, CancellationToken cancellationToken) =>
        HandleAsync(command, trace: null, cancellationToken);

    /// <param name="trace">不為 null 時記錄處理過程（例如送給 LLM 的官方片段），供除錯與評估使用。</param>
    public async Task<ReviewDetails> HandleAsync(CreateReviewCommand command, ReviewTrace? trace, CancellationToken cancellationToken)
    {
        var createdAt = timeProvider.GetUtcNow();
        var analyses = await analyzer.AnalyzeAsync([new SourceFile(command.FileName, command.Code)], command.Settings, cancellationToken);
        return await ReviewAsync(command, analyses[0], createdAt, trace, cancellationToken);
    }

    /// <summary>
    /// 一次審查多個檔案：Roslyn 以同一個 Compilation 分析（彼此的型別都能解析），之後每個檔案各自查官方引用、
    /// 請 LLM 提供建議，並各建立一筆 Review。結果依檔案順序回傳。
    /// </summary>
    /// <param name="traces">不為 null 時，依檔案順序各記錄一份處理過程；數量必須與檔案數相同。</param>
    public async Task<IReadOnlyList<ReviewDetails>> HandleAsync(
        CreateReviewBatchCommand command, IReadOnlyList<ReviewTrace>? traces, CancellationToken cancellationToken)
    {
        if (traces is not null && traces.Count != command.Files.Count)
        {
            throw new ArgumentException("traces 的數量必須與檔案數相同。", nameof(traces));
        }

        var createdAt = timeProvider.GetUtcNow();
        var analyses = await analyzer.AnalyzeAsync(command.Files.Select(f => new SourceFile(f.FileName, f.Code)).ToList(), command.Settings, cancellationToken);

        // 依序處理：LLM 一次只處理一個請求（本機 Ollama），平行送出只會排隊。
        var reviews = new List<ReviewDetails>(command.Files.Count);
        for (var i = 0; i < command.Files.Count; i++)
        {
            var file = command.Files[i];
            reviews.Add(await ReviewAsync(
                new CreateReviewCommand(file.FileName, file.Code, command.TargetFramework, file.ChangedLines, command.Settings, command.AdditionalFindings),
                analyses[i],
                createdAt,
                traces?[i],
                cancellationToken));
        }

        return reviews;
    }

    /// <summary>以分析結果完成一個檔案的 Review：套用異動範圍、查官方引用、請 LLM 提供建議，然後保存。</summary>
    private async Task<ReviewDetails> ReviewAsync(
        CreateReviewCommand command, CodeAnalysisResult fullAnalysis, DateTimeOffset createdAt, ReviewTrace? trace, CancellationToken cancellationToken)
    {
        var review = CodeReview.Create(
            SourceFileName.Create(command.FileName),
            command.TargetFramework,
            ContentHash.Compute(command.Code),
            createdAt,
            "分析中。");

        var (analysis, scopeNote) = ApplyScope(fullAnalysis, command.ChangedLines);
        var references = await referenceFinder.FindAsync(analysis.Diagnostics, cancellationToken);

        // 只有規則沒有提供修正方式的診斷才交給 LLM；代號依序編為 D1、D2…
        var labeled = analysis.Diagnostics.Where(d => d.Suggestion is null).Select((d, i) => new LabeledDiagnostic($"D{i + 1}", d)).ToList();
        var roslynFindings = analysis.Diagnostics.Select(d => ToFinding(d, references.ReferencesFor(d.Id), d.Suggestion)).ToList();

        var (findings, adviceNote, modelName) = await AdviseAsync(command, analysis, labeled, roslynFindings, references, trace, cancellationToken);

        review.Complete(Summarize(analysis, references, RuleSuggestionNote(analysis) + adviceNote, scopeNote + command.Settings?.Describe()), modelName, findings, timeProvider.GetUtcNow());

        await repository.AddAsync(review, cancellationToken);
        return ReviewMapper.ToDetails(review);
    }

    private async Task<(IReadOnlyList<ReviewFinding> Findings, string AdviceNote, string? ModelName)> AdviseAsync(
        CreateReviewCommand command,
        CodeAnalysisResult analysis,
        IReadOnlyList<LabeledDiagnostic> diagnostics,
        IReadOnlyList<ReviewFinding> roslynFindings,
        GuidelineReferences references,
        ReviewTrace? trace,
        CancellationToken cancellationToken)
    {
        var allDiagnostics = analysis.Diagnostics;
        if (advisor is null)
        {
            return (roslynFindings, "未設定 LLM，因此沒有 AI 建議。", null);
        }

        // 請求有指定時以請求為準，否則沿用伺服器設定。
        var allowFindings = command.AdditionalFindings ?? advisor.AllowsAdditionalFindings;

        if (diagnostics.Count == 0 && !allowFindings)
        {
            var note = allDiagnostics.Count == 0 ? "沒有已確認診斷，不需 AI 提供改善建議。" : "不需 AI 提供改善建議。";
            return (roslynFindings, note, null);
        }

        if (command.Code.Length > advisor.MaxCodeLength)
        {
            return (roslynFindings, $"程式碼超過 {advisor.MaxCodeLength:N0} 字元，未請 AI 提供建議。", null);
        }

        var (evidence, selected) = await CollectEvidenceAsync(
            command.Code, command.TargetFramework, references, allowFindings, cancellationToken);
        trace?.RecordEvidence(ToTrace(evidence, references, selected));
        var request = new ReviewAdviceRequest(command.FileName, command.Code, diagnostics, evidence, analysis.Declarations, allowFindings);

        ValidatedAdvice validated;
        var invalidCode = 0;
        try
        {
            var advice = await advisor.AdviseAsync(request, cancellationToken);
            if (!allowFindings)
            {
                advice = advice with { Findings = [] };
            }

            (advice, invalidCode) = RemoveInvalidCode(advice, request, command, trace);

            var citationScores = await citationVerifier.ScoreAsync(advice, evidence, cancellationToken);
            validated = ReviewAdviceValidator.Validate(advice, request, roslynFindings, citationScores, analysis.Declarations);
            trace?.RecordAdviceRejections(validated.RejectionDetails);
        }
        catch (ReviewAdviceFormatException)
        {
            return (roslynFindings, $"AI（{advisor.ModelName}）回應格式錯誤，已略過 AI 建議。", null);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            return (roslynFindings, $"AI（{advisor.ModelName}）呼叫失敗（逾時或無法連線），已略過 AI 建議。", null);
        }

        // Roslyn 診斷保留原本的證據等級，只補上 AI 的改善建議（規則已提供的修正方式維持不變）。
        var withSuggestions = allDiagnostics
            .Select(d => ToFinding(
                d,
                references.ReferencesFor(d.Id),
                d.Suggestion ?? (diagnostics.FirstOrDefault(l => ReferenceEquals(l.Diagnostic, d)) is { } labeled
                    ? validated.SuggestionsByDiagnosticLabel.GetValueOrDefault(labeled.Label)
                    : null)))
            .ToList();

        // 額外建議也只保留落在異動行上的（模型看得到整個檔案）。
        var additional = validated.Findings.Where(f => InScope(command.ChangedLines, f.Lines.Start, f.Lines.End)).ToList();

        var adviceNote = DescribeAdvice(advisor.ModelName, validated with { Findings = additional }, allowFindings && evidence.Count > 0);
        if (allowFindings && evidence.Count == 0)
        {
            adviceNote += " " + NoEvidenceNote;
        }
        if (invalidCode > 0)
        {
            adviceNote += $" 已略過 {invalidCode} 項程式碼無法編譯的 AI 建議（例如以 new 建立抽象型別、呼叫不存在的方法）。";
        }

        return ([.. withSuggestions, .. additional], adviceNote, advisor.ModelName);
    }

    /// <summary>
    /// 移除程式碼一定無法編譯的建議（見 <see cref="ISuggestionCodeVerifier"/>）：診斷的建議整個不採用（仍保留診斷與官方引用），
    /// AI 額外問題只移除建議、保留問題本身。回傳移除的數量。
    /// </summary>
    private (ReviewAdvice Advice, int Removed) RemoveInvalidCode(
        ReviewAdvice advice, ReviewAdviceRequest request, CreateReviewCommand command, ReviewTrace? trace)
    {
        if (codeVerifier is null)
        {
            return (advice, 0);
        }

        var lines = request.Diagnostics.ToDictionary(d => d.Label, d => d.Diagnostic, StringComparer.OrdinalIgnoreCase);
        var diagnosticSuggestions = advice.DiagnosticSuggestions
            .Where(s => lines.ContainsKey(s.DiagnosticLabel.Trim()))
            .ToList();
        var locations = diagnosticSuggestions
            .Select(s => new SuggestionLocation(lines[s.DiagnosticLabel.Trim()].StartLine, s.Suggestion))
            .Concat(advice.Findings.Select(f => new SuggestionLocation(f.StartLine, f.Suggestion ?? string.Empty)))
            .ToList();
        var problems = codeVerifier.Verify(new SourceFile(command.FileName, command.Code), command.Settings, locations);

        var rejections = new List<ReviewAdviceRejection>();
        var invalidSuggestions = new HashSet<DiagnosticSuggestion>(ReferenceEqualityComparer.Instance);
        for (var i = 0; i < diagnosticSuggestions.Count; i++)
        {
            if (problems[i] is { } problem)
            {
                var diagnostic = lines[diagnosticSuggestions[i].DiagnosticLabel.Trim()];
                invalidSuggestions.Add(diagnosticSuggestions[i]);
                rejections.Add(new ReviewAdviceRejection(-1, "InvalidSuggestionCode", diagnostic.StartLine, diagnostic.EndLine, problem, diagnostic.Id, []));
            }
        }

        var findings = advice.Findings.Select((finding, i) =>
        {
            if (problems[diagnosticSuggestions.Count + i] is not { } problem)
            {
                return finding;
            }

            rejections.Add(new ReviewAdviceRejection(i, "InvalidSuggestionCode", finding.StartLine, finding.EndLine, problem, finding.Category, finding.EvidenceLabels));
            return finding with { Suggestion = null };
        }).ToList();

        trace?.RecordAdviceRejections(rejections);
        return (new ReviewAdvice([.. advice.DiagnosticSuggestions.Where(s => !invalidSuggestions.Contains(s))], findings), rejections.Count);
    }

    /// <summary>只保留與異動行重疊的診斷，並說明審查範圍；沒有指定異動行時審查整個檔案。</summary>
    internal static (CodeAnalysisResult Analysis, string Note) ApplyScope(CodeAnalysisResult analysis, IReadOnlyList<ChangedLineRange>? changedLines)
    {
        if (changedLines is null)
        {
            return (analysis, string.Empty);
        }

        var inScope = analysis.Diagnostics.Where(d => InScope(changedLines, d.StartLine, d.EndLine)).ToList();
        var lineCount = changedLines.SelectMany(r => Enumerable.Range(r.Start, r.End - r.Start + 1)).Distinct().Count();
        var note = $"只審查異動的 {lineCount} 行（{changedLines.Count} 段），未異動行上的 {analysis.Diagnostics.Count - inScope.Count} 項診斷已略過。";

        return (analysis with { Diagnostics = inScope }, note);
    }

    private static bool InScope(IReadOnlyList<ChangedLineRange>? changedLines, int startLine, int endLine) =>
        changedLines is null || changedLines.Any(r => r.Overlaps(startLine, endLine));

    /// <summary>
    /// 診斷引用的片段優先，再補上以程式碼檢索到的相關片段；開啟 AI 額外問題時，最後加上 LLM 挑選的片段。
    /// 只有額外問題會用到這些片段來找問題，關閉時不多花 LLM 呼叫。
    /// </summary>
    private async Task<(IReadOnlyList<LabeledEvidence> Evidence, IReadOnlySet<Guid> Selected)> CollectEvidenceAsync(
        string code, string? targetFramework, GuidelineReferences references, bool selectGuidelines, CancellationToken cancellationToken)
    {
        var related = await referenceFinder.FindRelatedAsync(code, topK: MaxEvidence, targetFramework, cancellationToken);
        var hits = references.ByDiagnosticId.Values.SelectMany(h => h)
            .Concat(related)
            .DistinctBy(h => h.ChunkId)
            .Take(MaxEvidence)
            .ToList();

        var selected = selectGuidelines
            ? (await referenceFinder.SelectAsync(code, [.. hits.Select(h => h.ChunkId)], targetFramework, cancellationToken)).Take(MaxSelectedEvidence).ToList()
            : [];
        hits.AddRange(selected);

        return (hits.Select((hit, i) => new LabeledEvidence($"E{i + 1}", hit)).ToList(), selected.Select(h => h.ChunkId).ToHashSet());
    }

    private static IEnumerable<EvidenceTrace> ToTrace(
        IReadOnlyList<LabeledEvidence> evidence, GuidelineReferences references, IReadOnlySet<Guid> selected)
    {
        var fromDiagnostics = references.ByDiagnosticId.Values.SelectMany(h => h).Select(h => h.ChunkId).ToHashSet();

        return evidence.Select(e => new EvidenceTrace(
            e.Label,
            fromDiagnostics.Contains(e.Hit.ChunkId) ? EvidenceSource.Diagnostic
                : selected.Contains(e.Hit.ChunkId) ? EvidenceSource.Selected
                : EvidenceSource.Related,
            e.Hit.ChunkId,
            e.Hit.Title,
            e.Hit.Heading,
            e.Hit.SourceUrl,
            e.Hit.Content));
    }

    private static ReviewFinding ToFinding(CodeDiagnostic d, IReadOnlyList<FindingReference> references, string? suggestion) => new(
        new LineRange(d.StartLine, d.EndLine),
        d.Severity,
        d.Category,
        d.Message,
        suggestion,
        d.Id,
        DomainEvidence.RoslynConfirmed,
        references);

    private static string RuleSuggestionNote(CodeAnalysisResult analysis)
    {
        var count = analysis.Diagnostics.Count(d => d.Suggestion is not null);
        return count == 0 ? string.Empty : $"{count} 項診斷由規則直接提供修正方式。";
    }

    private const string NoEvidenceNote = "沒有檢索到相關的官方規範，因此沒有進行 AI 規範檢查。";

    internal static string DescribeAdvice(string modelName, ValidatedAdvice advice, bool additionalFindings = false)
    {
        var text = $"AI（{modelName}）已為 {advice.SuggestionsByDiagnosticLabel.Count} 項已確認診斷提供改善建議。";

        if (additionalFindings && advice.Findings.Count == 0)
        {
            text += " AI 規範檢查沒有發現其他問題。";
        }
        else if (advice.Findings.Count > 0)
        {
            var supported = advice.Findings.Count(f => f.Evidence == DomainEvidence.GuidelineSupported);
            text += $" AI 另提出 {advice.Findings.Count} 項建議（官方規範佐證 {supported} 項、需要人工確認 {advice.Findings.Count - supported} 項）。";
            if (advice.Rejections.MergedFindings > 0)
            {
                text += $" 已合併重複的 AI 建議 {advice.Rejections.MergedFindings} 項。";
            }
        }

        var rejected = advice.Rejections;
        if (rejected.RejectedFindings > 0 || rejected.InvalidEvidence > 0 || rejected.IrrelevantEvidence > 0)
        {
            text += $" 已排除不合規的 AI 內容：行號超出範圍 {rejected.InvalidLines} 項、與 Roslyn 重複 {rejected.Duplicates} 項、"
                + $"命名大小寫已由 Roslyn 確認 {rejected.NamingCasing} 項、名稱已符合規範 {rejected.CompliantNames} 項、規範原文不符 {rejected.InvalidQuotes} 項、"
                + $"不存在的引用 {rejected.InvalidEvidence} 個、與內容無關的引用 {rejected.IrrelevantEvidence} 個。";
        }

        return text;
    }

    internal static string Summarize(CodeAnalysisResult analysis, GuidelineReferences references, string adviceSummary, string scopeNote = "")
    {
        var diagnostics = analysis.Diagnostics;
        var summary = diagnostics.Count == 0
            ? "Roslyn 分析完成，沒有發現問題。"
            : $"Roslyn 分析完成，共 {diagnostics.Count} 項（Error {Count(DomainSeverity.Error)}、Warning {Count(DomainSeverity.Warning)}、Info {Count(DomainSeverity.Info)}）。";
        summary += scopeNote;

        if (analysis.SkippedDiagnostics > 0)
        {
            summary += $"另有 {analysis.SkippedDiagnostics} 項診斷因缺少參考（例如沒有一起提交的其他檔案的型別、Source Generator 產生的程式碼）而略過。";
        }

        if (references.FailedLookups > 0)
        {
            summary += $"有 {references.FailedLookups} 項規則的官方文件引用查詢失敗。";
        }

        return summary + adviceSummary;

        int Count(DomainSeverity severity) => diagnostics.Count(d => d.Severity == severity);
    }
}
