using ReviewLens.Domain.Reviews;

namespace ReviewLens.Api.Features.Reviews;

public sealed class ReviewResponse
{
    public Guid ReviewId { get; init; }

    public string FileName { get; init; } = string.Empty;

    public string? TargetFramework { get; init; }

    public ReviewStatus Status { get; init; }

    public string Summary { get; init; } = string.Empty;

    public string? ModelName { get; init; }

    public DateTimeOffset CreatedAt { get; init; }

    public DateTimeOffset? CompletedAt { get; init; }

    public IReadOnlyList<FindingResponse> Findings { get; init; } = [];

    public static ReviewResponse From(CodeReview review) => new()
    {
        ReviewId = review.Id,
        FileName = review.FileName,
        TargetFramework = review.TargetFramework,
        Status = review.Status,
        Summary = review.Summary,
        ModelName = review.ModelName,
        CreatedAt = review.CreatedAt,
        CompletedAt = review.CompletedAt,
        Findings = review.Findings.Select(FindingResponse.From).ToList(),
    };
}

public sealed class FindingResponse
{
    public int StartLine { get; init; }

    public int EndLine { get; init; }

    public FindingSeverity Severity { get; init; }

    public string Category { get; init; } = string.Empty;

    public string Message { get; init; } = string.Empty;

    public string? Suggestion { get; init; }

    public string? DiagnosticId { get; init; }

    public FindingSource Source { get; init; }

    public IReadOnlyList<FindingReferenceResponse> References { get; init; } = [];

    public static FindingResponse From(ReviewFinding finding) => new()
    {
        StartLine = finding.StartLine,
        EndLine = finding.EndLine,
        Severity = finding.Severity,
        Category = finding.Category,
        Message = finding.Message,
        Suggestion = finding.Suggestion,
        DiagnosticId = finding.DiagnosticId,
        Source = finding.Source,
        References = finding.References
            .Select(r => new FindingReferenceResponse { Title = r.Title, Url = r.Url, ChunkId = r.ChunkId })
            .ToList(),
    };
}

public sealed class FindingReferenceResponse
{
    public string Title { get; init; } = string.Empty;

    public string Url { get; init; } = string.Empty;

    public Guid? ChunkId { get; init; }
}
