using ReviewLens.Application.Abstractions;
using ReviewLens.Application.Common;
using ReviewLens.Domain.Reviews;

namespace ReviewLens.Application.Reviews;

public sealed class ReviewService(IReviewRepository repository, TimeProvider timeProvider)
{
    /// <summary>Roslyn / Ollama 尚未接上時的狀態說明。</summary>
    public const string AnalysisNotConfiguredSummary =
        "已收到程式碼。分析引擎（Roslyn、知識庫檢索、Ollama）尚未接上，目前不產生任何 Finding。";

    public async Task<ReviewDetails> CreateAsync(CreateReviewCommand command, CancellationToken cancellationToken)
    {
        var review = CodeReview.Create(
            command.FileName,
            command.TargetFramework,
            ContentHash.Sha256(command.Code),
            timeProvider.GetUtcNow());

        // 依計畫書：不得預填假診斷。分析流程（Phase 4）完成前，Review 維持 Pending 且無 Finding。
        review.MarkPending(AnalysisNotConfiguredSummary);

        await repository.AddAsync(review, cancellationToken);
        return ReviewMapper.ToDetails(review);
    }

    public async Task<ReviewDetails?> GetAsync(Guid id, CancellationToken cancellationToken)
    {
        var review = await repository.GetByIdAsync(id, cancellationToken);
        return review is null ? null : ReviewMapper.ToDetails(review);
    }
}
