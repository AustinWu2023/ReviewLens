using FastEndpoints;
using ReviewLens.Api.Features.Reviews.GetReview;
using ReviewLens.Application.Reviews;

namespace ReviewLens.Api.Features.Reviews.CreateReview;

public sealed class CreateReviewEndpoint(ReviewService reviewService) : Endpoint<CreateReviewRequest, ReviewResponse>
{
    public override void Configure()
    {
        Post("/api/reviews");
        AllowAnonymous();
        Description(b => b.WithTags("Reviews").ProducesProblemDetails(400));
        Summary(s =>
        {
            s.Summary = "提交 C# 原始碼，建立 Code Review";
            s.Description = "目前分析引擎（Roslyn、知識庫檢索、Ollama）尚未接上，Review 會維持 Pending 且不產生 Finding。";
            s.ExampleRequest = new CreateReviewRequest
            {
                FileName = "UserService.cs",
                Code = "public class userService { public async void SaveUser() {} }",
                TargetFramework = "net10.0",
            };
            s.Responses[201] = "已建立 Review";
            s.Responses[400] = "輸入驗證失敗";
        });
    }

    public override async Task HandleAsync(CreateReviewRequest req, CancellationToken ct)
    {
        var review = await reviewService.CreateAsync(
            new CreateReviewCommand(req.FileName, req.Code, req.TargetFramework), ct);

        await Send.CreatedAtAsync<GetReviewEndpoint>(
            new { id = review.Id },
            ReviewResponse.From(review),
            cancellation: ct);
    }
}
