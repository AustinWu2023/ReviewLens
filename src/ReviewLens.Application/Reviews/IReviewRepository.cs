using ReviewLens.Domain.Reviews;

namespace ReviewLens.Application.Reviews;

public interface IReviewRepository
{
    Task AddAsync(CodeReview review, CancellationToken cancellationToken);

    Task<CodeReview?> GetByIdAsync(ReviewId id, CancellationToken cancellationToken);
}
