using System.Text.Json.Serialization;

namespace ReviewLens.Api.Reviews;

/// <summary>Code Review 結果。</summary>
/// <param name="ReviewId">Review 識別碼。</param>
/// <param name="FileName">檔案名稱。</param>
/// <param name="TargetFramework">目標框架。</param>
/// <param name="Status">處理狀態。</param>
/// <param name="Summary">結果摘要。</param>
/// <param name="ModelName">產生 Review 的模型；尚未接上 LLM 時為 null。</param>
/// <param name="CreatedAt">建立時間（UTC）。</param>
/// <param name="CompletedAt">完成時間（UTC）。</param>
/// <param name="Findings">審查發現。</param>
/// <param name="Debug">除錯資訊；只有建立 Review 時指定 <c>debug=true</c> 才會出現。</param>
public sealed record ReviewResponse(
    Guid ReviewId,
    string FileName,
    string? TargetFramework,
    ReviewStatus Status,
    string Summary,
    string? ModelName,
    DateTimeOffset CreatedAt,
    DateTimeOffset? CompletedAt,
    IReadOnlyList<FindingResponse> Findings,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ReviewDebugResponse? Debug = null);

/// <summary>Review 的除錯資訊（不保存，只在建立時回傳）。</summary>
/// <param name="AdviceRequested">是否有呼叫 LLM。</param>
/// <param name="Evidence">送給 LLM 的官方片段，依代號順序。</param>
/// <param name="AdviceRejections">validator 捨棄 AI 建議的逐筆原因。</param>
public sealed record ReviewDebugResponse(bool AdviceRequested, IReadOnlyList<EvidenceResponse> Evidence, IReadOnlyList<AdviceRejectionResponse> AdviceRejections);

/// <summary>AI 建議被 validator 捨棄的診斷資訊。</summary>
public sealed record AdviceRejectionResponse(
    int FindingIndex,
    string Reason,
    int StartLine,
    int EndLine,
    string? Identifier,
    string? Category,
    IReadOnlyList<string> EvidenceLabels);

/// <summary>送給 LLM 的單一官方片段。</summary>
/// <param name="Label">代號，例如 E1。</param>
/// <param name="Source">來源：診斷的引用（Diagnostic）或以程式碼內容檢索到的相關片段（Related）。</param>
/// <param name="Content">片段內容，用來確認送出的是哪一條規範（同一章節可能有多條）。</param>
public sealed record EvidenceResponse(string Label, EvidenceSource Source, Guid ChunkId, string Title, string? Heading, string Url, string Content);

/// <summary>單項審查發現。</summary>
public sealed record FindingResponse(
    int StartLine,
    int EndLine,
    FindingSeverity Severity,
    string Category,
    string Message,
    string? Suggestion,
    string? DiagnosticId,
    FindingSource Source,
    IReadOnlyList<FindingReferenceResponse> References);

/// <summary>引用的官方文件來源。</summary>
public sealed record FindingReferenceResponse(string Title, string Url, Guid? ChunkId);
