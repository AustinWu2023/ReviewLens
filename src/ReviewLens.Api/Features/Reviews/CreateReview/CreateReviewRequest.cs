namespace ReviewLens.Api.Features.Reviews.CreateReview;

/// <summary>建立 Code Review 的請求。</summary>
/// <param name="FileName">檔案名稱，必須是 .cs 檔，不可包含路徑。</param>
/// <param name="Code">要審查的 C# 原始碼（單一檔案）。</param>
/// <param name="TargetFramework">目標框架，例如 net10.0。</param>
public sealed record CreateReviewRequest(string FileName, string Code, string? TargetFramework);
