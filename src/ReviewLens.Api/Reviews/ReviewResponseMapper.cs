using AppReviews = ReviewLens.Application.Reviews;

namespace ReviewLens.Api.Reviews;

/// <summary>Application 結果 DTO → API Response。</summary>
public static class ReviewResponseMapper
{
    public static ReviewResponse ToResponse(AppReviews.ReviewDetails review) => new(
        review.Id,
        review.FileName,
        review.TargetFramework,
        ToStatus(review.Status),
        review.Summary,
        review.ModelName,
        review.CreatedAt,
        review.CompletedAt,
        review.Findings.Select(ToResponse).ToList());

    public static ReviewDebugResponse ToDebug(AppReviews.CreateReview.ReviewTrace trace) => new(
        trace.AdviceRequested,
        trace.Evidence
            .Select(e => new EvidenceResponse(e.Label, ToEvidenceSource(e.Source), e.ChunkId, e.Title, e.Heading, e.SourceUrl, e.Content))
            .ToList(),
        trace.AdviceRejections
            .Select(r => new AdviceRejectionResponse(r.FindingIndex, r.Reason, r.StartLine, r.EndLine, r.Identifier, r.Category, r.EvidenceLabels))
            .ToList());

    public static EvidenceSource ToEvidenceSource(AppReviews.CreateReview.EvidenceSource source) => source switch
    {
        AppReviews.CreateReview.EvidenceSource.Diagnostic => EvidenceSource.Diagnostic,
        AppReviews.CreateReview.EvidenceSource.Related => EvidenceSource.Related,
        AppReviews.CreateReview.EvidenceSource.Selected => EvidenceSource.Selected,
        _ => throw new ArgumentOutOfRangeException(nameof(source), source, null),
    };

    public static FindingResponse ToResponse(AppReviews.ReviewFindingDetails finding) => new(
        finding.StartLine,
        finding.EndLine,
        ToSeverity(finding.Severity),
        finding.Category,
        finding.Message,
        finding.Suggestion,
        finding.DiagnosticId,
        ToSource(finding.Evidence),
        finding.References.Select(r => new FindingReferenceResponse(r.Title, r.Url, r.ChunkId)).ToList());

    public static ReviewStatus ToStatus(AppReviews.ReviewStatus status) => status switch
    {
        AppReviews.ReviewStatus.Pending => ReviewStatus.Pending,
        AppReviews.ReviewStatus.Completed => ReviewStatus.Completed,
        AppReviews.ReviewStatus.Failed => ReviewStatus.Failed,
        _ => throw new ArgumentOutOfRangeException(nameof(status), status, null),
    };

    public static FindingSeverity ToSeverity(AppReviews.FindingSeverity severity) => severity switch
    {
        AppReviews.FindingSeverity.Info => FindingSeverity.Info,
        AppReviews.FindingSeverity.Warning => FindingSeverity.Warning,
        AppReviews.FindingSeverity.Error => FindingSeverity.Error,
        _ => throw new ArgumentOutOfRangeException(nameof(severity), severity, null),
    };

    /// <summary>Application 的 EvidenceLevel 對應到 API 既有的 FindingSource（對外欄位名稱維持 source，避免破壞契約）。</summary>
    public static FindingSource ToSource(AppReviews.EvidenceLevel evidence) => evidence switch
    {
        AppReviews.EvidenceLevel.RoslynConfirmed => FindingSource.RoslynConfirmed,
        AppReviews.EvidenceLevel.GuidelineSupported => FindingSource.GuidelineSupported,
        AppReviews.EvidenceLevel.NeedsHumanReview => FindingSource.NeedsHumanReview,
        _ => throw new ArgumentOutOfRangeException(nameof(evidence), evidence, null),
    };
}
