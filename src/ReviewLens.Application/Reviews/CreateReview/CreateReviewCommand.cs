namespace ReviewLens.Application.Reviews.CreateReview;

/// <summary>建立 Code Review 的輸入。</summary>
public sealed record CreateReviewCommand(string FileName, string Code, string? TargetFramework);
