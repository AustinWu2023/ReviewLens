using ReviewLens.Domain.Reviews;

namespace ReviewLens.Application.Abstractions;

public interface IReviewRepository
{
    Task AddAsync(CodeReview review, CancellationToken cancellationToken);

    Task<CodeReview?> GetByIdAsync(Guid id, CancellationToken cancellationToken);
}
