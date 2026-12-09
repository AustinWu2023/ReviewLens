using FastEndpoints;
using ReviewLens.Application.Reviews.GetReview;

namespace ReviewLens.Api.Reviews.GetReview;

public sealed class GetReviewEndpoint(GetReviewHandler handler) : Endpoint<GetReviewRequest, ReviewResponse>
{
    public override void Configure()
    {
        Get("/api/reviews/{id:guid}");
        AllowAnonymous();
        Description(b => b.WithTags("Reviews").Produces(404));
        Summary(s =>
        {
            s.Summary = "取得 Code Review 結果";
            s.Description = "設定 PostgreSQL 時從資料庫讀取；未設定時存在記憶體，API 重啟後會清空。";
            s.Responses[200] = "Review 結果";
            s.Responses[404] = "找不到該 Review";
        });
    }

    public override async Task HandleAsync(GetReviewRequest req, CancellationToken ct)
    {
        var review = await handler.HandleAsync(new GetReviewQuery(req.Id), ct);
        if (review is null)
        {
            await Send.NotFoundAsync(ct);
            return;
        }

        await Send.OkAsync(ReviewResponseMapper.ToResponse(review), ct);
    }
}
