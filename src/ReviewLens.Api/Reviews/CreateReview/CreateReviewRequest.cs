namespace ReviewLens.Api.Reviews.CreateReview;

/// <summary>建立 Code Review 的請求。</summary>
/// <param name="FileName">檔案名稱，必須是 .cs 檔，不可包含路徑。</param>
/// <param name="Code">要審查的 C# 原始碼（單一檔案）。</param>
/// <param name="TargetFramework">目標框架，例如 net10.0。</param>
/// <param name="ChangedLines">只審查這些行（例如 Git Diff 的異動行）；不指定時審查整個檔案。</param>
public sealed record CreateReviewRequest(
    string FileName,
    string Code,
    string? TargetFramework,
    IReadOnlyList<ChangedLineRange>? ChangedLines = null);

/// <summary>異動的行號範圍，從 1 開始，含頭尾。</summary>
/// <param name="Start">起始行號。</param>
/// <param name="End">結束行號（大於或等於 Start）。</param>
public sealed record ChangedLineRange(int Start, int End);
