namespace ReviewLens.Api.Knowledge.ImportDocument;

/// <summary>匯入官方文件的請求。</summary>
/// <param name="Title">文件標題。</param>
/// <param name="SourceUrl">引用用的 Learn 網址，必須與白名單記錄一致。</param>
/// <param name="Content">Markdown 原始內容。</param>
/// <param name="SourcePath">dotnet/docs Repository 內的路徑，必須在白名單內；也用來判斷是否為同一份文件。</param>
/// <param name="SourceRevision">dotnet/docs 的 commit SHA；只是版本資訊，不影響是否為同一份文件。</param>
/// <param name="Category">分類，例如 Naming、Style、Reliability；不指定時使用白名單的設定。</param>
/// <param name="RuleId">CAxxxx / IDExxxx 規則編號；不指定時使用白名單的設定。</param>
/// <param name="TargetFramework">最低適用的目標框架（netX.Y）；不指定時使用白名單的設定。</param>
/// <param name="Kind">規則類型；不指定時使用白名單的設定。AnalyzerRule 必須有 RuleId，其他類型不能有。</param>
public sealed record ImportDocumentRequest(
    string Title,
    string SourceUrl,
    string Content,
    string SourcePath,
    string SourceRevision,
    string? Category = null,
    string? RuleId = null,
    string? TargetFramework = null,
    GuidelineKind? Kind = null);
