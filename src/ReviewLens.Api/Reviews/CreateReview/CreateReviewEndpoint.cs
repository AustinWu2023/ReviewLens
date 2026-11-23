using FastEndpoints;
using ReviewLens.Api.Reviews.GetReview;
using ReviewLens.Application.Reviews.CreateReview;

namespace ReviewLens.Api.Reviews.CreateReview;

public sealed class CreateReviewEndpoint(CreateReviewHandler handler) : Endpoint<CreateReviewRequest, ReviewResponse>
{
    public override void Configure()
    {
        Post("/api/reviews");
        AllowAnonymous();
        Description(b => b.WithTags("Reviews").ProducesProblemDetails(400));
        Summary(s =>
        {
            s.Summary = "提交 C# 原始碼，建立 Code Review";
            s.Description = "以 Roslyn 分析單一 C# 檔案並附上官方文件引用；設定 Ollama 時由 LLM 補上改善建議。指定 changedLines 時只回報與這些行重疊的 Finding（例如只審查 Git Diff 的異動）。";
            s.ExampleRequest = new CreateReviewRequest(
                "UserService.cs",
                "public class userService { public async void SaveUser() {} }",
                "net10.0");
            s.Responses[201] = "已建立 Review";
            s.Responses[400] = "輸入驗證失敗";
        });
    }

    public override async Task HandleAsync(CreateReviewRequest req, CancellationToken ct)
    {
        var review = await handler.HandleAsync(
            new CreateReviewCommand(
                req.FileName,
                req.Code,
                req.TargetFramework,
                req.ChangedLines?.Select(r => new Application.Reviews.CreateReview.ChangedLineRange(r.Start, r.End)).ToList()),
            ct);

        await Send.CreatedAtAsync<GetReviewEndpoint>(
            new { id = review.Id },
            ReviewResponseMapper.ToResponse(review),
            cancellation: ct);
    }
}
