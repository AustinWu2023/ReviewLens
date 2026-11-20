using ReviewLens.Domain.Common;
using ReviewLens.Domain.Reviews;
using DomainEvidence = ReviewLens.Domain.Reviews.EvidenceLevel;
using DomainSeverity = ReviewLens.Domain.Reviews.FindingSeverity;

namespace ReviewLens.Application.Reviews.CreateReview;

/// <summary>
/// Use case：提交 C# 原始碼，以 Roslyn 靜態分析產生 Finding，並附上官方文件引用（計畫書 9）。
/// 原始程式碼只用於分析，不保存也不執行。LLM 建議尚未接上（Phase 4b）。
/// </summary>
public sealed class CreateReviewHandler(
    IReviewRepository repository,
    ICodeAnalyzer analyzer,
    GuidelineReferenceFinder referenceFinder,
    TimeProvider timeProvider)
{
    public async Task<ReviewDetails> HandleAsync(CreateReviewCommand command, CancellationToken cancellationToken)
    {
        var review = CodeReview.Create(
            SourceFileName.Create(command.FileName),
            command.TargetFramework,
            ContentHash.Compute(command.Code),
            timeProvider.GetUtcNow(),
            "分析中。");

        var analysis = await analyzer.AnalyzeAsync(command.FileName, command.Code, cancellationToken);
        var references = await referenceFinder.FindAsync(analysis.Diagnostics, cancellationToken);

        var findings = analysis.Diagnostics
            .Select(d => new ReviewFinding(
                new LineRange(d.StartLine, d.EndLine),
                d.Severity,
                d.Category,
                d.Message,
                suggestion: null,
                d.Id,
                DomainEvidence.RoslynConfirmed,
                references.ByDiagnosticId.GetValueOrDefault(d.Id, [])))
            .ToList();

        review.Complete(Summarize(analysis, references), modelName: null, findings, timeProvider.GetUtcNow());

        await repository.AddAsync(review, cancellationToken);
        return ReviewMapper.ToDetails(review);
    }

    internal static string Summarize(CodeAnalysisResult analysis, GuidelineReferences references)
    {
        var diagnostics = analysis.Diagnostics;
        var summary = diagnostics.Count == 0
            ? "Roslyn 分析完成，沒有發現問題。"
            : $"Roslyn 分析完成，共 {diagnostics.Count} 項（Error {Count(DomainSeverity.Error)}、Warning {Count(DomainSeverity.Warning)}、Info {Count(DomainSeverity.Info)}）。";

        if (analysis.SkippedDiagnostics > 0)
        {
            summary += $"另有 {analysis.SkippedDiagnostics} 項診斷因單檔分析缺少參考（例如其他檔案的型別）而略過。";
        }

        if (references.FailedLookups > 0)
        {
            summary += $"有 {references.FailedLookups} 項規則的官方文件引用查詢失敗。";
        }

        return summary + "尚未接上 LLM，因此沒有 AI 建議。";

        int Count(DomainSeverity severity) => diagnostics.Count(d => d.Severity == severity);
    }
}
