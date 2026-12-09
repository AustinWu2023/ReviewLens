using Microsoft.EntityFrameworkCore;
using ReviewLens.Domain.Knowledge;
using ReviewLens.Domain.Reviews;

namespace ReviewLens.Infrastructure.Database;

/// <summary>ReviewLens 的 PostgreSQL 資料庫；各 Aggregate 的對應設定放在所屬功能資料夾。</summary>
public sealed class ReviewLensDbContext(DbContextOptions<ReviewLensDbContext> options) : DbContext(options)
{
    public DbSet<CodeReview> CodeReviews => Set<CodeReview>();

    public DbSet<KnowledgeDocument> KnowledgeDocuments => Set<KnowledgeDocument>();

    public DbSet<KnowledgeChunk> KnowledgeChunks => Set<KnowledgeChunk>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasPostgresExtension("vector");
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(ReviewLensDbContext).Assembly);
    }
}
