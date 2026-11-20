using ReviewLens.Domain.Common;

namespace ReviewLens.Domain.Reviews;

/// <summary>
/// 一次 Code Review（Aggregate Root）。不保存原始程式碼，只保存雜湊。
/// 狀態只能 Pending → Completed 或 Pending → Failed。
/// </summary>
public sealed class CodeReview : Entity<ReviewId>
{
    private readonly List<ReviewFinding> _findings = [];

    private CodeReview(ReviewId id, SourceFileName fileName, string? targetFramework, ContentHash inputHash, DateTimeOffset createdAt, string summary)
        : base(id)
    {
        FileName = fileName;
        TargetFramework = targetFramework;
        InputHash = inputHash;
        CreatedAt = createdAt;
        Summary = summary;
        Status = ReviewStatus.Pending;
    }

    public SourceFileName FileName { get; }

    public string? TargetFramework { get; }

    public ContentHash InputHash { get; }

    public ReviewStatus Status { get; private set; }

    public string Summary { get; private set; }

    /// <summary>產生 Review 的模型名稱；尚未接上 LLM 時為 null。</summary>
    public string? ModelName { get; private set; }

    public DateTimeOffset CreatedAt { get; }

    public DateTimeOffset? CompletedAt { get; private set; }

    public IReadOnlyList<ReviewFinding> Findings => _findings;

    /// <summary>建立一筆 Pending 的 Review。</summary>
    /// <param name="summary">目前狀態的說明，例如「分析引擎尚未接上」。</param>
    public static CodeReview Create(
        SourceFileName fileName,
        string? targetFramework,
        ContentHash inputHash,
        DateTimeOffset createdAt,
        string summary)
    {
        ArgumentNullException.ThrowIfNull(fileName);
        ArgumentNullException.ThrowIfNull(inputHash);
        ArgumentException.ThrowIfNullOrWhiteSpace(summary);

        return new CodeReview(ReviewId.New(), fileName, targetFramework, inputHash, createdAt, summary);
    }

    public void Complete(string summary, string? modelName, IEnumerable<ReviewFinding> findings, DateTimeOffset completedAt)
    {
        EnsurePending(nameof(Complete));
        EnsureNotBeforeCreation(completedAt);
        ArgumentException.ThrowIfNullOrWhiteSpace(summary);
        ArgumentNullException.ThrowIfNull(findings);

        _findings.AddRange(findings);
        Summary = summary;
        ModelName = modelName;
        Status = ReviewStatus.Completed;
        CompletedAt = completedAt;
    }

    public void Fail(string reason, DateTimeOffset failedAt)
    {
        EnsurePending(nameof(Fail));
        EnsureNotBeforeCreation(failedAt);
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);

        Summary = reason;
        Status = ReviewStatus.Failed;
        CompletedAt = failedAt;
    }

    private void EnsurePending(string operation)
    {
        if (Status != ReviewStatus.Pending)
        {
            throw new DomainException($"只有 Pending 的 Review 可以執行 {operation}，目前狀態為 {Status}。");
        }
    }

    private void EnsureNotBeforeCreation(DateTimeOffset time)
    {
        if (time < CreatedAt)
        {
            throw new DomainException("完成時間不可早於建立時間。");
        }
    }
}
