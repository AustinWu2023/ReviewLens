using System.Text.RegularExpressions;
using ReviewLens.Infrastructure.Knowledge;

namespace ReviewLens.UnitTests.Knowledge;

/// <summary>檢查 datasets/microsoft-docs/sources.json 的內容是否符合計畫書 6.2 的規則。</summary>
public sealed partial class KnowledgeSourceCatalogTests
{
    private static readonly JsonKnowledgeSourceCatalog Catalog = JsonKnowledgeSourceCatalog.Load(JsonKnowledgeSourceCatalog.DefaultPath);

    [Fact]
    public void Whitelist_HasAtLeast20Documents_PinnedToFullCommitSha()
    {
        Assert.True(Catalog.Sources.Count >= 20, $"目前只有 {Catalog.Sources.Count} 份");
        Assert.Matches("^[0-9a-f]{40}$", Catalog.Revision);
    }

    [Fact]
    public void EveryDocument_IsDotnetDocsMarkdown_WithLearnUrlForCitation()
    {
        Assert.All(Catalog.Sources, source =>
        {
            Assert.StartsWith("docs/", source.Path);
            Assert.EndsWith(".md", source.Path);
            Assert.StartsWith("https://learn.microsoft.com/dotnet/", source.LearnUrl);
            Assert.False(string.IsNullOrWhiteSpace(source.Category));
        });
    }

    [Fact]
    public void RuleIds_UseAnalyzerFormat()
    {
        Assert.All(Catalog.Sources.Where(s => s.RuleId is not null), s => Assert.Matches(RuleIdPattern(), s.RuleId!));
    }

    [Fact]
    public void EveryExplicitlyEnabledRule_HasAnOfficialDocumentForCitation()
    {
        Assert.All(
            ReviewLens.Infrastructure.Reviews.Analysis.RoslynCodeAnalyzer.EnabledRules.Keys,
            id => Assert.Contains(Catalog.Sources, s => s.RuleId == id));
    }

    [Fact]
    public void SecurityDocuments_IncludeTheInjectionRules_AndGeneralSqlGuidance()
    {
        var security = Catalog.Sources.Where(s => s.Category == "Security").ToList();

        Assert.Equal(["CA2100", "CA3001", "CA3003", "CA3006"], security.Where(s => s.RuleId is not null).Select(s => s.RuleId!).Order().ToList());
        Assert.Contains(security, s => s.RuleId is null && s.Path == "docs/framework/data/adonet/secure-data-access.md");
    }

    [Fact]
    public void Find_IsExactPathMatch()
    {
        var source = Catalog.Find("docs/fundamentals/code-analysis/quality-rules/ca2007.md");

        Assert.Equal("CA2007", source!.RuleId);
        Assert.Null(Catalog.Find("docs/fundamentals/code-analysis/quality-rules/CA2007.md"));
        Assert.Null(Catalog.Find("/docs/fundamentals/code-analysis/quality-rules/ca2007.md"));
    }

    [GeneratedRegex(@"^(CA|IDE)\d{4}$")]
    private static partial Regex RuleIdPattern();
}
