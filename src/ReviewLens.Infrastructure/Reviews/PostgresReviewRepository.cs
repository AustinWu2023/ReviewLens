using Microsoft.EntityFrameworkCore;
using ReviewLens.Application.Reviews;
using ReviewLens.Domain.Reviews;
using ReviewLens.Infrastructure.Database;

namespace ReviewLens.Infrastructure.Reviews;

/// <summary>以 PostgreSQL 保存 Code Review（不保存原始程式碼，只保存雜湊）。</summary>
public sealed class PostgresReviewRepository(ReviewLensDbContext db) : IReviewRepository
{
    public async Task AddAsync(CodeReview review, CancellationToken cancellationToken)
    {
        db.CodeReviews.Add(review);
        await db.SaveChangesAsync(cancellationToken);
    }

    public Task<CodeReview?> GetByIdAsync(ReviewId id, CancellationToken cancellationToken) =>
        db.CodeReviews.AsNoTracking().SingleOrDefaultAsync(r => r.Id == id, cancellationToken);
}
