namespace ReviewLens.Domain.Reviews;

/// <summary>Finding 有多少證據支持（計畫書 9.2）。</summary>
public enum EvidenceLevel
{
    /// <summary>Roslyn 有明確診斷。</summary>
    RoslynConfirmed,

    /// <summary>官方規範片段支持的建議。</summary>
    GuidelineSupported,

    /// <summary>證據不足，需要人工確認。</summary>
    NeedsHumanReview,
}
