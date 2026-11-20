using ReviewLens.Api.Reviews;
using ReviewLens.IntegrationTests.TestSupport;
using AppReviews = ReviewLens.Application.Reviews;

namespace ReviewLens.IntegrationTests.Reviews;

/// <summary>Application enum 新增值卻忘了更新 API mapper 時，這些測試會失敗。</summary>
public sealed class ReviewContractMappingTests
{
    public static TheoryData<AppReviews.ReviewStatus> Statuses => EnumTheoryData.All<AppReviews.ReviewStatus>();
    public static TheoryData<AppReviews.FindingSeverity> Severities => EnumTheoryData.All<AppReviews.FindingSeverity>();
    public static TheoryData<AppReviews.EvidenceLevel> Sources => EnumTheoryData.All<AppReviews.EvidenceLevel>();

    [Theory]
    [MemberData(nameof(Statuses))]
    public void ReviewStatus_IsMapped(AppReviews.ReviewStatus value) =>
        Assert.Equal(value.ToString(), ReviewResponseMapper.ToStatus(value).ToString());

    [Theory]
    [MemberData(nameof(Severities))]
    public void FindingSeverity_IsMapped(AppReviews.FindingSeverity value) =>
        Assert.Equal(value.ToString(), ReviewResponseMapper.ToSeverity(value).ToString());

    [Theory]
    [MemberData(nameof(Sources))]
    public void EvidenceLevel_IsMappedToFindingSource(AppReviews.EvidenceLevel value) =>
        Assert.Equal(value.ToString(), ReviewResponseMapper.ToSource(value).ToString());
}
