using DomainReviews = ReviewLens.Domain.Reviews;

namespace ReviewLens.Application.Reviews;

/// <summary>Domain entity → Application 結果 DTO。</summary>
internal static class ReviewMapper
{
    public static ReviewDetails ToDetails(DomainReviews.CodeReview review) => new(
        review.Id.Value,
        review.FileName.Value,
        review.TargetFramework,
        ToStatus(review.Status),
        review.Summary,
        review.ModelName,
        review.CreatedAt,
        review.CompletedAt,
        review.Findings.Select(ToDetails).ToList());

    public static ReviewFindingDetails ToDetails(DomainReviews.ReviewFinding finding) => new(
        finding.Lines.Start,
        finding.Lines.End,
        ToSeverity(finding.Severity),
        finding.Category,
        finding.Message,
        finding.Suggestion,
        finding.DiagnosticId,
        ToEvidence(finding.Evidence),
        finding.References.Select(r => new FindingReferenceDetails(r.Title, r.Url, r.ChunkId?.Value)).ToList());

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

    public static EvidenceLevel ToEvidence(DomainReviews.EvidenceLevel evidence) => evidence switch
    {
        DomainReviews.EvidenceLevel.RoslynConfirmed => EvidenceLevel.RoslynConfirmed,
        DomainReviews.EvidenceLevel.GuidelineSupported => EvidenceLevel.GuidelineSupported,
        DomainReviews.EvidenceLevel.NeedsHumanReview => EvidenceLevel.NeedsHumanReview,
        _ => throw new ArgumentOutOfRangeException(nameof(evidence), evidence, null),
    };
}
