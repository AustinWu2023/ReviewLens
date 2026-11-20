namespace ReviewLens.Domain.Reviews;

/// <summary>一次 Code Review 請求與其結果。不保存原始程式碼，只保存雜湊。</summary>
public sealed class CodeReview
{
    private readonly List<ReviewFinding> _findings = [];

    private CodeReview(Guid id, string fileName, string? targetFramework, string inputHash, DateTimeOffset createdAt)
    {
        Id = id;
        FileName = fileName;
        TargetFramework = targetFramework;
        InputHash = inputHash;
        CreatedAt = createdAt;
        Status = ReviewStatus.Pending;
        Summary = string.Empty;
    }

    public Guid Id { get; }

    public string FileName { get; }

    public string? TargetFramework { get; }

    /// <summary>輸入程式碼的 SHA-256（十六進位）。</summary>
    public string InputHash { get; }

    public ReviewStatus Status { get; private set; }

    public string Summary { get; private set; }

    /// <summary>產生 Review 的模型名稱；尚未接上 LLM 時為 null。</summary>
    public string? ModelName { get; private set; }

    public DateTimeOffset CreatedAt { get; }

    public DateTimeOffset? CompletedAt { get; private set; }

    public IReadOnlyList<ReviewFinding> Findings => _findings;

    public static CodeReview Create(string fileName, string? targetFramework, string inputHash, DateTimeOffset createdAt)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);
        ArgumentException.ThrowIfNullOrWhiteSpace(inputHash);

        return new CodeReview(Guid.NewGuid(), fileName, targetFramework, inputHash, createdAt);
    }

    public void MarkPending(string summary)
    {
        Status = ReviewStatus.Pending;
        Summary = summary;
    }

    public void Complete(string summary, string? modelName, IEnumerable<ReviewFinding> findings, DateTimeOffset completedAt)
    {
        _findings.Clear();
        _findings.AddRange(findings);
        Summary = summary;
        ModelName = modelName;
        Status = ReviewStatus.Completed;
        CompletedAt = completedAt;
    }

    public void Fail(string reason, DateTimeOffset completedAt)
    {
        Summary = reason;
        Status = ReviewStatus.Failed;
        CompletedAt = completedAt;
    }
}
