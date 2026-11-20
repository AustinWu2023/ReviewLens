using ReviewLens.Api.Knowledge.ImportDocument;
using ReviewLens.IntegrationTests.TestSupport;
using AppImport = ReviewLens.Application.Knowledge.ImportDocument;

namespace ReviewLens.IntegrationTests.Knowledge;

/// <summary>Application enum 新增值卻忘了更新 API mapper 時，這些測試會失敗。</summary>
public sealed class KnowledgeContractMappingTests
{
    public static TheoryData<AppImport.ImportOutcome> Outcomes => EnumTheoryData.All<AppImport.ImportOutcome>();

    [Theory]
    [MemberData(nameof(Outcomes))]
    public void ImportOutcome_IsMapped(AppImport.ImportOutcome value) =>
        Assert.Equal(value.ToString(), ImportDocumentMapper.ToOutcome(value).ToString());
}
