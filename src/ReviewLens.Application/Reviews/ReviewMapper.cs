using DomainReviews = ReviewLens.Domain.Reviews;

namespace ReviewLens.Application.Reviews;

/// <summary>Domain entity → Application 結果 DTO。</summary>
internal static class ReviewMapper
{
    public static ReviewDetails ToDetails(DomainReviews.CodeReview review) => new(
        review.Id,
        review.FileName,
        review.TargetFramework,
        ToStatus(review.Status),
        review.Summary,
        review.ModelName,
        review.CreatedAt,
        review.CompletedAt,
        review.Findings.Select(ToDetails).ToList());

    public static ReviewFindingDetails ToDetails(DomainReviews.ReviewFinding finding) => new(
        finding.StartLine,
        finding.EndLine,
        ToSeverity(finding.Severity),
        finding.Category,
        finding.Message,
        finding.Suggestion,
        finding.DiagnosticId,
        ToSource(finding.Source),
        finding.References.Select(r => new FindingReferenceDetails(r.Title, r.Url, r.ChunkId)).ToList());

    public static ReviewStatus ToStatus(DomainReviews.ReviewStatus status) => status switch
    {
        DomainReviews.ReviewStatus.Pending => ReviewStatus.Pending,
        DomainReviews.ReviewStatus.Completed => ReviewStatus.Completed,
        DomainReviews.ReviewStatus.Failed => ReviewStatus.Failed,
        _ => throw new ArgumentOutOfRangeException(nameof(status), status, null),
    };

    public static FindingSeverity ToSeverity(DomainReviews.FindingSeverity severity) => severity switch
    {
        DomainReviews.FindingSeverity.Info => FindingSeverity.Info,
        DomainReviews.FindingSeverity.Warning => FindingSeverity.Warning,
        DomainReviews.FindingSeverity.Error => FindingSeverity.Error,
        _ => throw new ArgumentOutOfRangeException(nameof(severity), severity, null),
    };

    public static FindingSource ToSource(DomainReviews.FindingSource source) => source switch
    {
        DomainReviews.FindingSource.RoslynConfirmed => FindingSource.RoslynConfirmed,
        DomainReviews.FindingSource.GuidelineSupported => FindingSource.GuidelineSupported,
        DomainReviews.FindingSource.NeedsHumanReview => FindingSource.NeedsHumanReview,
        _ => throw new ArgumentOutOfRangeException(nameof(source), source, null),
    };
}
