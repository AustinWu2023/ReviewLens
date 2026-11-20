namespace ReviewLens.Domain.Reviews;

/// <summary>單項 Code Review 發現（Value Object）。</summary>
public sealed record ReviewFinding
{
    public ReviewFinding(
        LineRange lines,
        FindingSeverity severity,
        string category,
        string message,
        string? suggestion,
        string? diagnosticId,
        EvidenceLevel evidence,
        IReadOnlyList<FindingReference> references)
    {
        ArgumentNullException.ThrowIfNull(lines);
        ArgumentException.ThrowIfNullOrWhiteSpace(category);
        ArgumentException.ThrowIfNullOrWhiteSpace(message);
        ArgumentNullException.ThrowIfNull(references);

        Lines = lines;
        Severity = severity;
        Category = category;
        Message = message;
        Suggestion = suggestion;
        DiagnosticId = diagnosticId;
        Evidence = evidence;
        References = references;
    }

    public LineRange Lines { get; }

    public FindingSeverity Severity { get; }

    public string Category { get; }

    public string Message { get; }

    public string? Suggestion { get; }

    /// <summary>Roslyn 診斷代碼，例如 CS1998、CA2007、IDE1006。</summary>
    public string? DiagnosticId { get; }

    public EvidenceLevel Evidence { get; }

    public IReadOnlyList<FindingReference> References { get; }
}
