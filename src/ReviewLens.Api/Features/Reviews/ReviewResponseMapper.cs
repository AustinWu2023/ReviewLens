using AppReviews = ReviewLens.Application.Reviews;

namespace ReviewLens.Api.Features.Reviews;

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

    public static FindingResponse ToResponse(AppReviews.ReviewFindingDetails finding) => new(
        finding.StartLine,
        finding.EndLine,
        ToSeverity(finding.Severity),
        finding.Category,
        finding.Message,
        finding.Suggestion,
        finding.DiagnosticId,
        ToSource(finding.Source),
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

    public static FindingSource ToSource(AppReviews.FindingSource source) => source switch
    {
        AppReviews.FindingSource.RoslynConfirmed => FindingSource.RoslynConfirmed,
        AppReviews.FindingSource.GuidelineSupported => FindingSource.GuidelineSupported,
        AppReviews.FindingSource.NeedsHumanReview => FindingSource.NeedsHumanReview,
        _ => throw new ArgumentOutOfRangeException(nameof(source), source, null),
    };
}
