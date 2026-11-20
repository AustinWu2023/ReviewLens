using ReviewLens.Domain.Reviews;

namespace ReviewLens.Application.Reviews.GetReview;

/// <summary>Use case：取得已建立的 Code Review。</summary>
public sealed class GetReviewHandler(IReviewRepository repository)
{
    public async Task<ReviewDetails?> HandleAsync(GetReviewQuery query, CancellationToken cancellationToken)
    {
        var review = await repository.GetByIdAsync(new ReviewId(query.Id), cancellationToken);
        return review is null ? null : ReviewMapper.ToDetails(review);
    }
}
