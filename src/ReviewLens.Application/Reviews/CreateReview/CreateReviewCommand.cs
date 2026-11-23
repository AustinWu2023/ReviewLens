namespace ReviewLens.Application.Reviews.CreateReview;

/// <summary>建立 Code Review 的輸入。</summary>
/// <param name="ChangedLines">只審查這些行（例如 Git Diff 的異動行）；null 表示審查整個檔案。</param>
public sealed record CreateReviewCommand(
    string FileName,
    string Code,
    string? TargetFramework,
    IReadOnlyList<ChangedLineRange>? ChangedLines = null);

/// <summary>異動的行號範圍（從 1 開始，含頭尾）。</summary>
public sealed record ChangedLineRange(int Start, int End)
{
    /// <summary>與指定的行號範圍是否有重疊。</summary>
    public bool Overlaps(int startLine, int endLine) => startLine <= End && endLine >= Start;
}
