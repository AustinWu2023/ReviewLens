namespace ReviewLens.Api.Features.Reviews.CreateReview;

public sealed class CreateReviewRequest
{
    /// <summary>檔案名稱，必須是 .cs 檔，不可包含路徑。</summary>
    public string FileName { get; init; } = string.Empty;

    /// <summary>要審查的 C# 原始碼（單一檔案）。</summary>
    public string Code { get; init; } = string.Empty;

    /// <summary>目標框架，例如 net10.0。</summary>
    public string? TargetFramework { get; init; }
}
