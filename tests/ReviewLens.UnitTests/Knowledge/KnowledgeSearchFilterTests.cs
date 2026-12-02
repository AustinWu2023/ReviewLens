using ReviewLens.Application.Knowledge;
using ReviewLens.Application.Knowledge.SearchKnowledge;
using ReviewLens.Domain.Common;
using ReviewLens.Infrastructure.Knowledge;
using DomainKnowledge = ReviewLens.Domain.Knowledge;

namespace ReviewLens.UnitTests.Knowledge;

/// <summary>Metadata 篩選：各條件之間為 AND、同一條件的值之間為 OR；目標框架排除需要較新版本的文件。</summary>
public sealed class KnowledgeSearchFilterTests
{
    [Theory]
    [InlineData("net9.0", "net8.0", false)]
    [InlineData("net9.0", "net9.0", true)]
    [InlineData("net9.0", "net10.0", true)]
    [InlineData(null, "net8.0", true)]
    [InlineData("net9.0", null, true)]
    [InlineData("net9.0", "net48", true)]
    public void TargetFramework_ExcludesOnlyDocumentsRequiringANewerVersion(string? documentMinimum, string? target, bool expected) =>
        Assert.Equal(expected, TargetFrameworks.IsApplicable(documentMinimum, target));

    [Fact]
    public void MatchesDocument_CombinesConditionsWithAnd_AndValuesWithOr()
    {
        var filter = new KnowledgeSearchFilter(Categories: ["naming", "Async"], Kinds: [GuidelineKind.DesignGuideline]);

        Assert.True(filter.MatchesDocument("docs/a.md", "Naming", null, GuidelineKind.DesignGuideline, null));
        Assert.True(filter.MatchesDocument("docs/b.md", "Async", null, GuidelineKind.DesignGuideline, null));
        Assert.False(filter.MatchesDocument("docs/c.md", "Naming", null, GuidelineKind.CodingStyle, null));
        Assert.False(filter.MatchesDocument("docs/d.md", "Security", null, GuidelineKind.DesignGuideline, null));
        Assert.False(filter.MatchesDocument("docs/e.md", null, null, GuidelineKind.DesignGuideline, null));
    }

    [Fact]
    public void MatchesDocument_ByRuleId_IgnoresCase_AndExcludesDocumentsWithoutRuleId()
    {
        var filter = new KnowledgeSearchFilter(RuleIds: ["ca2007"]);

        Assert.True(filter.MatchesDocument("docs/ca2007.md", "Async", "CA2007", GuidelineKind.AnalyzerRule, null));
        Assert.False(filter.MatchesDocument("docs/ca1849.md", "Async", "CA1849", GuidelineKind.AnalyzerRule, null));
        Assert.False(filter.MatchesDocument("docs/async.md", "Async", null, GuidelineKind.DesignGuideline, null));
    }

    [Fact]
    public void MatchesChunk_ByStrength_ExcludesChunksWithoutMarker()
    {
        var filter = new KnowledgeSearchFilter(Strengths: [GuidelineStrength.Do, GuidelineStrength.DoNot]);

        Assert.True(filter.MatchesChunk(GuidelineStrength.Do));
        Assert.False(filter.MatchesChunk(GuidelineStrength.Avoid));
        Assert.False(filter.MatchesChunk(null));
        Assert.True(new KnowledgeSearchFilter().MatchesChunk(null));
    }

    [Fact]
    public void SearchHandler_WithoutConditions_PassesNoFilter()
    {
        Assert.Null(SearchKnowledgeHandler.ToFilter(new SearchKnowledgeQuery("q", 5)));
        Assert.Equal(["Naming"], SearchKnowledgeHandler.ToFilter(new SearchKnowledgeQuery("q", 5, Categories: ["Naming"]))!.Categories);
    }

    [Fact]
    public async Task InMemoryStore_AppliesDocumentAndChunkFilters()
    {
        var store = new InMemoryKnowledgeStore();
        await SaveAsync(store, "docs/names.md", "Naming", null, null, "✔️ DO name classes with nouns.", "Naming overview with nouns.");
        await SaveAsync(store, "docs/ca1710.md", "Naming", "CA1710", null, "Identifiers should have correct suffix nouns.");
        await SaveAsync(store, "aspnetcore/hybrid.md", "Caching", null, "net9.0", "HybridCache nouns.");

        async Task<IReadOnlyList<string>> Search(KnowledgeSearchFilter filter) =>
            (await store.SearchAsync("nouns", 10, null, filter, CancellationToken.None)).Hits.Select(h => h.Content).ToList();

        Assert.Equal(["✔️ DO name classes with nouns."], await Search(new KnowledgeSearchFilter(Strengths: [GuidelineStrength.Do])));
        Assert.Equal(["Identifiers should have correct suffix nouns."], await Search(new KnowledgeSearchFilter(Kinds: [GuidelineKind.AnalyzerRule])));
        Assert.DoesNotContain("HybridCache nouns.", await Search(new KnowledgeSearchFilter(TargetFramework: "net8.0")));
        Assert.Contains("HybridCache nouns.", await Search(new KnowledgeSearchFilter(TargetFramework: "net9.0")));

        var hit = (await store.SearchAsync("classes", 1, null, null, CancellationToken.None)).Hits.Single();
        Assert.Equal(("Naming", GuidelineKind.DesignGuideline, GuidelineStrength.Do), (hit.Category, hit.Kind, hit.Strength));
    }

    private static Task SaveAsync(InMemoryKnowledgeStore store, string path, string category, string? ruleId, string? targetFramework, params string[] chunks)
    {
        var document = DomainKnowledge.KnowledgeDocument.Create(
            path, $"https://learn.microsoft.com/{path}", ContentHash.Compute(path), DateTimeOffset.UnixEpoch, path, "rev", category,
            ruleId is null ? null : DomainKnowledge.RuleId.Create(ruleId), targetFramework);
        foreach (var chunk in chunks)
        {
            document.AddChunk(null, chunk);
        }

        return store.SaveAsync(document, null, null, CancellationToken.None);
    }
}
