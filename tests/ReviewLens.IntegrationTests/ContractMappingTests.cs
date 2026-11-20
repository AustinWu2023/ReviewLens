using ReviewLens.Api.Features.Knowledge.ImportDocument;
using ReviewLens.Api.Features.Reviews;
using AppKnowledge = ReviewLens.Application.Knowledge;
using AppReviews = ReviewLens.Application.Reviews;

namespace ReviewLens.IntegrationTests;

/// <summary>Application enum 新增值卻忘了更新 API mapper 時，這些測試會失敗。</summary>
public sealed class ContractMappingTests
{
    public static TheoryData<AppReviews.ReviewStatus> Statuses => EnumTheoryData.All<AppReviews.ReviewStatus>();
    public static TheoryData<AppReviews.FindingSeverity> Severities => EnumTheoryData.All<AppReviews.FindingSeverity>();
    public static TheoryData<AppReviews.FindingSource> Sources => EnumTheoryData.All<AppReviews.FindingSource>();
    public static TheoryData<AppKnowledge.ImportOutcome> Outcomes => EnumTheoryData.All<AppKnowledge.ImportOutcome>();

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
    public void FindingSource_IsMapped(AppReviews.FindingSource value) =>
        Assert.Equal(value.ToString(), ReviewResponseMapper.ToSource(value).ToString());

    [Theory]
    [MemberData(nameof(Outcomes))]
    public void ImportOutcome_IsMapped(AppKnowledge.ImportOutcome value) =>
        Assert.Equal(value.ToString(), ImportDocumentMapper.ToOutcome(value).ToString());
}
