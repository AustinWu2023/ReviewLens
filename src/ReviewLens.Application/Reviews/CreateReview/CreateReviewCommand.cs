namespace ReviewLens.Application.Reviews.CreateReview;

/// <summary>建立 Code Review 的輸入。</summary>
/// <param name="ChangedLines">只審查這些行（例如 Git Diff 的異動行）；null 表示審查整個檔案。</param>
/// <param name="Settings">專案設定（.csproj 與 .editorconfig）；null 時使用預設的設定。</param>
/// <param name="AdditionalFindings">是否開啟 AI 規範檢查（讓模型依官方規範提出 Roslyn 以外的問題）；null 時沿用伺服器設定。</param>
public sealed record CreateReviewCommand(
    string FileName,
    string Code,
    string? TargetFramework,
    IReadOnlyList<ChangedLineRange>? ChangedLines = null,
    ProjectSettings? Settings = null,
    bool? AdditionalFindings = null);

/// <summary>一次審查多個檔案的輸入：所有檔案一起分析（彼此的型別都能解析），每個檔案各建立一筆 Review。</summary>
/// <param name="Files">要審查的檔案，依這個順序回傳結果。</param>
/// <param name="TargetFramework">所有檔案共用的目標框架。</param>
/// <param name="Settings">所有檔案共用的專案設定（.csproj 與 .editorconfig）；null 時使用預設的設定。</param>
/// <param name="AdditionalFindings">是否開啟 AI 規範檢查；null 時沿用伺服器設定。</param>
public sealed record CreateReviewBatchCommand(
    IReadOnlyList<ReviewFileInput> Files, string? TargetFramework, ProjectSettings? Settings = null, bool? AdditionalFindings = null);

/// <summary>批次中的單一檔案。</summary>
/// <param name="ChangedLines">只審查這些行；null 表示審查整個檔案。</param>
public sealed record ReviewFileInput(string FileName, string Code, IReadOnlyList<ChangedLineRange>? ChangedLines = null);

/// <summary>異動的行號範圍（從 1 開始，含頭尾）。</summary>
public sealed record ChangedLineRange(int Start, int End)
{
    /// <summary>與指定的行號範圍是否有重疊。</summary>
    public bool Overlaps(int startLine, int endLine) => startLine <= End && endLine >= Start;
}
