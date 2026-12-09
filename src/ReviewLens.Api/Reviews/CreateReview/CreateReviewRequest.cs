using FastEndpoints;

namespace ReviewLens.Api.Reviews.CreateReview;

/// <summary>建立 Code Review 的請求。</summary>
/// <param name="FileName">檔案名稱，必須是 .cs 檔，不可包含路徑。</param>
/// <param name="Code">要審查的 C# 原始碼（單一檔案）。</param>
/// <param name="TargetFramework">目標框架，例如 net10.0。</param>
/// <param name="ChangedLines">只審查這些行（例如 Git Diff 的異動行）；不指定時審查整個檔案。</param>
/// <param name="ProjectFile">選用：.csproj 的內容，套用 Nullable、ImplicitUsings、&lt;Using&gt;、NoWarn 與 LangVersion；只當文字解析，不執行 MSBuild。</param>
/// <param name="EditorConfig">選用：.editorconfig 的內容，套用規則嚴重程度（dotnet_diagnostic.*.severity）與分析器選項。</param>
/// <param name="Debug">查詢參數 <c>debug=true</c>：在回應中加入除錯資訊（例如送給 LLM 的官方片段）；需要設定 <c>Reviews:AllowDebug=true</c>。</param>
/// <param name="Format">查詢參數 <c>format=html</c>：回傳 HTML 報告，問題標在對應的程式碼行；預設 <c>json</c>。</param>
/// <param name="AdditionalFindings">選用：是否開啟 AI 規範檢查（讓 LLM 依官方規範提出 Roslyn 以外的問題，每個檔案約多 15 秒）；省略時沿用伺服器設定 <c>Ollama:AllowAdditionalFindings</c>。沒有設定 Ollama 時不影響結果。</param>
public sealed record CreateReviewRequest(
    string FileName,
    string Code,
    string? TargetFramework,
    IReadOnlyList<ChangedLineRange>? ChangedLines = null,
    string? ProjectFile = null,
    string? EditorConfig = null,
    [property: QueryParam] bool Debug = false,
    [property: QueryParam] ReviewFormat Format = ReviewFormat.Json,
    bool? AdditionalFindings = null) : IReviewFileInput, IProjectSettingsInput;

/// <summary>異動的行號範圍，從 1 開始，含頭尾。</summary>
/// <param name="Start">起始行號。</param>
/// <param name="End">結束行號（大於或等於 Start）。</param>
public sealed record ChangedLineRange(int Start, int End);
