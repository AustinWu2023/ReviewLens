using FastEndpoints;
using ReviewLens.Api.Reviews.CreateReview;

namespace ReviewLens.Api.Reviews.CreateReviewBatch;

/// <summary>一次審查多個 C# 檔案的請求。</summary>
/// <param name="Files">要審查的檔案（同一個專案）；一起分析，彼此的型別都能解析。結果依這個順序回傳。</param>
/// <param name="TargetFramework">所有檔案共用的目標框架，例如 net10.0。</param>
/// <param name="ProjectFile">選用：所有檔案所屬專案的 .csproj 內容，套用 Nullable、ImplicitUsings、&lt;Using&gt;、NoWarn 與 LangVersion；只當文字解析，不執行 MSBuild。</param>
/// <param name="EditorConfig">選用：.editorconfig 的內容，套用規則嚴重程度（dotnet_diagnostic.*.severity）與分析器選項。</param>
/// <param name="Debug">查詢參數 <c>debug=true</c>：每個檔案的結果加入除錯資訊；需要設定 <c>Reviews:AllowDebug=true</c>。</param>
/// <param name="Format">查詢參數 <c>format=html</c>：回傳 HTML 報告；預設 <c>json</c>。</param>
/// <param name="AdditionalFindings">選用：是否開啟 AI 規範檢查（讓 LLM 依官方規範提出 Roslyn 以外的問題，每個檔案約多 15 秒）；省略時沿用伺服器設定 <c>Ollama:AllowAdditionalFindings</c>。沒有設定 Ollama 時不影響結果。</param>
public sealed record CreateReviewBatchRequest(
    IReadOnlyList<ReviewFileRequest> Files,
    string? TargetFramework = null,
    string? ProjectFile = null,
    string? EditorConfig = null,
    [property: QueryParam] bool Debug = false,
    [property: QueryParam] ReviewFormat Format = ReviewFormat.Json,
    bool? AdditionalFindings = null) : IProjectSettingsInput;

/// <summary>批次中的單一檔案。</summary>
/// <param name="FileName">檔案名稱，必須是 .cs 檔，不可包含路徑；同一批次中不可重複。</param>
/// <param name="Code">C# 原始碼。</param>
/// <param name="ChangedLines">只審查這些行（例如 Git Diff 的異動行）；不指定時審查整個檔案。</param>
public sealed record ReviewFileRequest(
    string FileName,
    string Code,
    IReadOnlyList<ChangedLineRange>? ChangedLines = null) : IReviewFileInput;

/// <summary>多檔 Review 的結果：每個檔案各一筆 Review，依請求的檔案順序。</summary>
/// <param name="Summary">整批的摘要（檔案數與問題數）。</param>
/// <param name="Reviews">每個檔案的 Review；可再以 <c>GET /api/reviews/{id}</c> 個別取得。</param>
public sealed record ReviewBatchResponse(string Summary, IReadOnlyList<ReviewResponse> Reviews);
