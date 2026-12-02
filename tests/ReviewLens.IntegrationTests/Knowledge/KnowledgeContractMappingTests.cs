using ReviewLens.Api.Knowledge;
using ReviewLens.Api.Knowledge.ImportDocument;
using ReviewLens.IntegrationTests.TestSupport;
using AppImport = ReviewLens.Application.Knowledge.ImportDocument;
using AppKnowledge = ReviewLens.Application.Knowledge;
using DomainKnowledge = ReviewLens.Domain.Knowledge;

namespace ReviewLens.IntegrationTests.Knowledge;

/// <summary>Application enum 新增值卻忘了更新 API mapper 時，這些測試會失敗。</summary>
public sealed class KnowledgeContractMappingTests
{
    public static TheoryData<AppImport.ImportOutcome> Outcomes => EnumTheoryData.All<AppImport.ImportOutcome>();

    [Theory]
    [MemberData(nameof(Outcomes))]
    public void ImportOutcome_IsMapped(AppImport.ImportOutcome value) =>
        Assert.Equal(value.ToString(), ImportDocumentMapper.ToOutcome(value).ToString());

    public static TheoryData<DomainKnowledge.GuidelineKind> DomainKinds => EnumTheoryData.All<DomainKnowledge.GuidelineKind>();

    public static TheoryData<DomainKnowledge.GuidelineStrength> DomainStrengths => EnumTheoryData.All<DomainKnowledge.GuidelineStrength>();

    public static TheoryData<GuidelineKind> ContractKinds => EnumTheoryData.All<GuidelineKind>();

    public static TheoryData<GuidelineStrength> ContractStrengths => EnumTheoryData.All<GuidelineStrength>();

    [Theory]
    [MemberData(nameof(DomainKinds))]
    public void GuidelineKind_IsMappedThroughEveryLayer(DomainKnowledge.GuidelineKind value)
    {
        var application = AppKnowledge.KnowledgeMetadataMapper.ToKind(value);

        Assert.Equal(value, AppKnowledge.KnowledgeMetadataMapper.ToDomain(application));
        Assert.Equal(value.ToString(), KnowledgeContractMapper.ToContract(application).ToString());
    }

    [Theory]
    [MemberData(nameof(DomainStrengths))]
    public void GuidelineStrength_IsMappedThroughEveryLayer(DomainKnowledge.GuidelineStrength value)
    {
        var application = AppKnowledge.KnowledgeMetadataMapper.ToStrength(value)!.Value;

        Assert.Equal(value, AppKnowledge.KnowledgeMetadataMapper.ToDomain(application));
        Assert.Equal(value.ToString(), KnowledgeContractMapper.ToContract(application).ToString());
    }

    [Theory]
    [MemberData(nameof(ContractKinds))]
    public void ContractGuidelineKind_IsMapped(GuidelineKind value) =>
        Assert.Equal(value.ToString(), KnowledgeContractMapper.ToApplication(value).ToString());

    [Theory]
    [MemberData(nameof(ContractStrengths))]
    public void ContractGuidelineStrength_IsMapped(GuidelineStrength value) =>
        Assert.Equal(value.ToString(), KnowledgeContractMapper.ToApplication(value).ToString());
}
