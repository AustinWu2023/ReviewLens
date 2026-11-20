namespace ReviewLens.Api.Features.Reviews;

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

/// <summary>引用的官方文件來源。</summary>
public sealed record FindingReferenceResponse(string Title, string Url, Guid? ChunkId);
