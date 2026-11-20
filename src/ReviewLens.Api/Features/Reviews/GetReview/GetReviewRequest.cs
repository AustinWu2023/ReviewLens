namespace ReviewLens.Api.Features.Reviews.GetReview;

/// <summary>取得 Code Review 的請求。</summary>
/// <param name="Id">Review 識別碼（路由參數）。</param>
public sealed record GetReviewRequest(Guid Id);
