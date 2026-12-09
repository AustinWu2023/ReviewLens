namespace ReviewLens.Api.Reviews;

// API 對外契約的 enum。與 Application / Domain 分開定義，
// 內層改名或新增值時不會意外改變 API 格式；對應關係集中在 ReviewResponseMapper。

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

public enum EvidenceSource
{
    Diagnostic,
    Related,
    Selected,
}

public enum FindingSource
{
    RoslynConfirmed,
    GuidelineSupported,
    NeedsHumanReview,
}

/// <summary>建立 Review 的回應格式。</summary>
public enum ReviewFormat
{
    /// <summary>JSON（<see cref="ReviewResponse"/>）。</summary>
    Json,

    /// <summary>給人閱讀的 HTML 報告：問題標在對應的程式碼行。</summary>
    Html,
}
