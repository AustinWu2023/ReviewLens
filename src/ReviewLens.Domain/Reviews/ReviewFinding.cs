namespace ReviewLens.Domain.Reviews;

/// <summary>單項 Code Review 發現。</summary>
public sealed record ReviewFinding(
    int StartLine,
    int EndLine,
    FindingSeverity Severity,
    string Category,
    string Message,
    string? Suggestion,
    string? DiagnosticId,
    FindingSource Source,
    IReadOnlyList<FindingReference> References);
