namespace ReviewLens.Web.Reviews;

// ReviewLens.Api 的 JSON 介面規格（POST /api/reviews/batch）。
// Web 不引用 Api 專案，只依 HTTP 介面規格自行定義需要的欄位；沒有用到的欄位（例如 debug）不定義，API 新增欄位也不受影響。

/// <summary>多檔 Review 的請求。</summary>
/// <param name="Files">要審查的檔案。</param>
/// <param name="TargetFramework">目標框架，例如 net10.0。</param>
/// <param name="ProjectFile">選用：.csproj 的內容。</param>
/// <param name="EditorConfig">選用：.editorconfig 的內容。</param>
/// <param name="AdditionalFindings">是否開啟 AI 規範檢查（LLM 依官方文件提出 Roslyn 以外的問題）；null 時沿用 API 的設定。</param>
public sealed record ReviewBatchRequest(
    IReadOnlyList<ReviewFileRequest> Files,
    string? TargetFramework,
    string? ProjectFile = null,
    string? EditorConfig = null,
    bool? AdditionalFindings = null);

/// <summary>批次中的單一檔案。</summary>
/// <param name="FileName">檔案名稱（不含路徑）。</param>
/// <param name="Code">C# 原始碼。</param>
public sealed record ReviewFileRequest(string FileName, string Code);

/// <summary>多檔 Review 的結果。</summary>
/// <param name="Summary">整批的摘要。</param>
/// <param name="Reviews">每個檔案的 Review，依請求的檔案順序。</param>
public sealed record ReviewBatchResponse(string Summary, IReadOnlyList<ReviewResponse> Reviews);

/// <summary>單一檔案的 Review。</summary>
public sealed record ReviewResponse(
    Guid ReviewId,
    string FileName,
    string? TargetFramework,
    ReviewStatus Status,
    string Summary,
    string? ModelName,
    DateTimeOffset CreatedAt,
    DateTimeOffset? CompletedAt,
    IReadOnlyList<FindingResponse> Findings);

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

/// <summary>引用的官方文件。</summary>
public sealed record FindingReferenceResponse(string Title, string Url, Guid? ChunkId);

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

public enum FindingSource
{
    RoslynConfirmed,
    GuidelineSupported,
    NeedsHumanReview,
}
