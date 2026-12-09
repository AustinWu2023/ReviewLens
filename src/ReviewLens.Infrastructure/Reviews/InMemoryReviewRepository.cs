using System.Collections.Concurrent;
using ReviewLens.Application.Reviews;
using ReviewLens.Domain.Reviews;

namespace ReviewLens.Infrastructure.Reviews;

/// <summary>記憶體儲存，沒有設定 PostgreSQL 時使用（例如測試環境）；應用程式重啟後資料會消失。</summary>
public sealed class InMemoryReviewRepository : IReviewRepository
{
    private readonly ConcurrentDictionary<ReviewId, CodeReview> _reviews = new();

    public Task AddAsync(CodeReview review, CancellationToken cancellationToken)
    {
        _reviews[review.Id] = review;
        return Task.CompletedTask;
    }

    public Task<CodeReview?> GetByIdAsync(ReviewId id, CancellationToken cancellationToken) =>
        Task.FromResult(_reviews.GetValueOrDefault(id));
}
