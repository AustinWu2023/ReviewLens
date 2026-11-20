namespace ReviewLens.Application.Reviews;

// Application 層的契約 enum，與 Domain enum 分開，避免 Domain 變動直接影響外層。
// 對應關係集中在 ReviewMapper。

public enum ReviewStatus
{
    Pending,
    Completed,
    Failed,
}

public enum FindingSeverity
{
    Info,
    Warning,
    Error,
}

/// <summary>Finding 有多少證據支持。</summary>
public enum EvidenceLevel
{
    RoslynConfirmed,
    GuidelineSupported,
    NeedsHumanReview,
}
