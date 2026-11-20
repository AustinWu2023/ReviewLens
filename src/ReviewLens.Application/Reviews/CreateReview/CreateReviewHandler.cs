using ReviewLens.Domain.Common;
using ReviewLens.Domain.Reviews;

namespace ReviewLens.Application.Reviews.CreateReview;

/// <summary>Use case：提交 C# 原始碼，建立 Code Review。</summary>
public sealed class CreateReviewHandler(IReviewRepository repository, TimeProvider timeProvider)
{
    /// <summary>Roslyn / Ollama 尚未接上時的狀態說明。</summary>
    public const string AnalysisNotConfiguredSummary =
        "已收到程式碼。分析引擎（Roslyn、知識庫檢索、Ollama）尚未接上，目前不產生任何 Finding。";

    public async Task<ReviewDetails> HandleAsync(CreateReviewCommand command, CancellationToken cancellationToken)
    {
        // 依計畫書：不得預填假診斷。分析流程（Phase 4）完成前，Review 維持 Pending 且無 Finding。
        var review = CodeReview.Create(
            SourceFileName.Create(command.FileName),
            command.TargetFramework,
            ContentHash.Compute(command.Code),
            timeProvider.GetUtcNow(),
            AnalysisNotConfiguredSummary);

        await repository.AddAsync(review, cancellationToken);
        return ReviewMapper.ToDetails(review);
    }
}
