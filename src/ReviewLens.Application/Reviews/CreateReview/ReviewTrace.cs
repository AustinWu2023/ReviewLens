namespace ReviewLens.Application.Reviews.CreateReview;

/// <summary>
/// 一次 Review 的處理紀錄（除錯與評估用，不保存）：記錄實際送給 LLM 的官方片段，
/// 用來分別量測「檢索有沒有找到正確的規範」與「模型有沒有辨識出違規」。
/// </summary>
public sealed class ReviewTrace
{
    private readonly List<EvidenceTrace> _evidence = [];
    private readonly List<ReviewAdviceRejection> _adviceRejections = [];

    /// <summary>是否有呼叫 LLM（未設定 LLM、沒有需要建議的診斷、程式碼過長時為 false）。</summary>
    public bool AdviceRequested { get; private set; }

    /// <summary>送給 LLM 的官方片段，依代號順序（E1、E2…）。</summary>
    public IReadOnlyList<EvidenceTrace> Evidence => _evidence;

    /// <summary>AI 建議被 validator 捨棄的逐筆原因；只供除錯與評估使用。</summary>
    public IReadOnlyList<ReviewAdviceRejection> AdviceRejections => _adviceRejections;

    internal void RecordEvidence(IEnumerable<EvidenceTrace> evidence)
    {
        AdviceRequested = true;
        _evidence.AddRange(evidence);
    }

    internal void RecordAdviceRejections(IEnumerable<ReviewAdviceRejection> rejections) =>
        _adviceRejections.AddRange(rejections);
}

/// <summary>單筆 AI 建議被捨棄的診斷資訊，不包含完整模型回應。</summary>
public sealed record ReviewAdviceRejection(
    int FindingIndex,
    string Reason,
    int StartLine,
    int EndLine,
    string? Identifier,
    string? Category,
    IReadOnlyList<string> EvidenceLabels);

/// <summary>送給 LLM 的單一官方片段。</summary>
/// <param name="Label">代號，例如 E1。</param>
/// <param name="Source">片段的來源：診斷的引用、以程式碼內容檢索到的相關片段，或 LLM 挑選的片段。</param>
/// <param name="Content">片段內容，用來確認送出的是哪一條規範（同一章節可能有多條）。</param>
public sealed record EvidenceTrace(
    string Label,
    EvidenceSource Source,
    Guid ChunkId,
    string Title,
    string? Heading,
    string SourceUrl,
    string Content);

/// <summary>官方片段的來源。</summary>
public enum EvidenceSource
{
    /// <summary>依 Roslyn 診斷的規則編號找到的引用。</summary>
    Diagnostic,

    /// <summary>以程式碼內容檢索到的相關片段。</summary>
    Related,

    /// <summary>由 LLM 依程式碼挑選的片段（開啟 AI 額外問題時）。</summary>
    Selected,
}
