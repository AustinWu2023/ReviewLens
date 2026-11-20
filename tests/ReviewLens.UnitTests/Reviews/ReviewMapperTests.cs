using ReviewLens.Application.Reviews;
using ReviewLens.Domain.Common;
using ReviewLens.Domain.Knowledge;
using ReviewLens.UnitTests.TestSupport;
using DomainReviews = ReviewLens.Domain.Reviews;

namespace ReviewLens.UnitTests.Reviews;

public sealed class ReviewMapperTests
{
    [Fact]
    public void ToDetails_MapsAllFields()
    {
        var createdAt = new DateTimeOffset(2026, 11, 20, 0, 0, 0, TimeSpan.Zero);
        var review = DomainReviews.CodeReview.Create(
            DomainReviews.SourceFileName.Create("UserService.cs"), "net10.0", ContentHash.Compute("code"), createdAt, "pending");
        var chunkId = KnowledgeChunkId.New();
        review.Complete(
            "1 項發現",
            "qwen2.5:3b",
            [
                new DomainReviews.ReviewFinding(
                    new DomainReviews.LineRange(3, 4),
                    DomainReviews.FindingSeverity.Warning,
                    "Naming",
                    "類別名稱應使用 PascalCase",
                    "改為 UserService",
                    "IDE1006",
                    DomainReviews.EvidenceLevel.GuidelineSupported,
                    [new DomainReviews.FindingReference("Naming Guidelines", "https://learn.microsoft.com/x", chunkId)]),
            ],
            createdAt.AddSeconds(5));

        var details = ReviewMapper.ToDetails(review);

        Assert.Equal(review.Id.Value, details.Id);
        Assert.Equal("UserService.cs", details.FileName);
        Assert.Equal("net10.0", details.TargetFramework);
        Assert.Equal(ReviewStatus.Completed, details.Status);
        Assert.Equal("qwen2.5:3b", details.ModelName);
        Assert.Equal(createdAt.AddSeconds(5), details.CompletedAt);

        var finding = Assert.Single(details.Findings);
        Assert.Equal((3, 4), (finding.StartLine, finding.EndLine));
        Assert.Equal(FindingSeverity.Warning, finding.Severity);
        Assert.Equal(EvidenceLevel.GuidelineSupported, finding.Evidence);
        Assert.Equal("IDE1006", finding.DiagnosticId);
        Assert.Equal(new FindingReferenceDetails("Naming Guidelines", "https://learn.microsoft.com/x", chunkId.Value), Assert.Single(finding.References));
    }

    // Domain 新增 enum 值卻忘了更新 mapper 時，這些測試會失敗。
    public static TheoryData<DomainReviews.ReviewStatus> DomainStatuses => EnumTheoryData.All<DomainReviews.ReviewStatus>();
    public static TheoryData<DomainReviews.FindingSeverity> DomainSeverities => EnumTheoryData.All<DomainReviews.FindingSeverity>();
    public static TheoryData<DomainReviews.EvidenceLevel> DomainEvidenceLevels => EnumTheoryData.All<DomainReviews.EvidenceLevel>();

    [Theory]
    [MemberData(nameof(DomainStatuses))]
    public void ToStatus_CoversEveryDomainValue(DomainReviews.ReviewStatus value) =>
        Assert.Equal(value.ToString(), ReviewMapper.ToStatus(value).ToString());

    [Theory]
    [MemberData(nameof(DomainSeverities))]
    public void ToSeverity_CoversEveryDomainValue(DomainReviews.FindingSeverity value) =>
        Assert.Equal(value.ToString(), ReviewMapper.ToSeverity(value).ToString());

    [Theory]
    [MemberData(nameof(DomainEvidenceLevels))]
    public void ToEvidence_CoversEveryDomainValue(DomainReviews.EvidenceLevel value) =>
        Assert.Equal(value.ToString(), ReviewMapper.ToEvidence(value).ToString());
}
