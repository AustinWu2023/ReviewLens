namespace ReviewLens.Application.Reviews;

/// <summary>Review 查詢結果。Application 對外的資料契約，不暴露 Domain entity。</summary>
public sealed record ReviewDetails(
    Guid Id,
    string FileName,
    string? TargetFramework,
    ReviewStatus Status,
    string Summary,
    string? ModelName,
    DateTimeOffset CreatedAt,
    DateTimeOffset? CompletedAt,
    IReadOnlyList<ReviewFindingDetails> Findings);

public sealed record ReviewFindingDetails(
    int StartLine,
    int EndLine,
    FindingSeverity Severity,
    string Category,
    string Message,
    string? Suggestion,
    string? DiagnosticId,
    EvidenceLevel Evidence,
    IReadOnlyList<FindingReferenceDetails> References);

public sealed record FindingReferenceDetails(string Title, string Url, Guid? ChunkId);
