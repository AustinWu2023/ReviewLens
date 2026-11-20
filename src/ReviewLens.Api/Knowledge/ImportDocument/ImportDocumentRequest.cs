namespace ReviewLens.Api.Knowledge.ImportDocument;

/// <summary>匯入官方文件的請求。</summary>
/// <param name="Title">文件標題。</param>
/// <param name="SourceUrl">官方文件 URL。</param>
/// <param name="Content">Markdown 原始內容。</param>
/// <param name="SourcePath">原始 Markdown 在 Repository 中的路徑；用來判斷是否為同一份文件，未提供時改用 SourceUrl。</param>
/// <param name="SourceRevision">Git commit 或版本識別；只是版本資訊，不影響是否為同一份文件。</param>
/// <param name="Category">分類，例如 Naming、Style、Reliability。</param>
/// <param name="RuleId">CAxxxx / IDExxxx 規則代碼。</param>
/// <param name="TargetFramework">適用的目標框架。</param>
public sealed record ImportDocumentRequest(
    string Title,
    string SourceUrl,
    string Content,
    string? SourcePath = null,
    string? SourceRevision = null,
    string? Category = null,
    string? RuleId = null,
    string? TargetFramework = null);
