namespace ReviewLens.Application.Reviews.CreateReview;

/// <summary>
/// 一次 Review 的處理紀錄（除錯與評估用，不保存）：記錄實際送給 LLM 的官方片段，
/// 用來分別量測「檢索有沒有找到正確的規範」與「模型有沒有辨識出違規」。
/// </summary>
public sealed class ReviewTrace
{
    private readonly List<EvidenceTrace> _evidence = [];

    /// <summary>是否有呼叫 LLM（未設定 LLM、沒有需要建議的診斷、程式碼過長時為 false）。</summary>
    public bool AdviceRequested { get; private set; }

    /// <summary>送給 LLM 的官方片段，依代號順序（E1、E2…）。</summary>
    public IReadOnlyList<EvidenceTrace> Evidence => _evidence;

    internal void RecordEvidence(IEnumerable<EvidenceTrace> evidence)
    {
        AdviceRequested = true;
        _evidence.AddRange(evidence);
    }
}

/// <summary>送給 LLM 的單一官方片段。</summary>
/// <param name="Label">代號，例如 E1。</param>
/// <param name="Source">片段的來源：診斷的引用，或以程式碼內容檢索到的相關片段。</param>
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
}
