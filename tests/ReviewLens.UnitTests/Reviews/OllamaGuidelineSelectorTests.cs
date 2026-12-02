using ReviewLens.Application.Knowledge;
using ReviewLens.Infrastructure.Reviews.Advice;

namespace ReviewLens.UnitTests.Reviews;

/// <summary>LLM 挑選規範的 Prompt 組成與回答解析。</summary>
public sealed class OllamaGuidelineSelectorTests
{
    [Fact]
    public void Problems_AreOnePerLine_WithoutListMarkers_AtMostThree()
    {
        var problems = OllamaGuidelineSelector.ParseProblems(
            "- Avoid calling Task.Wait; await tasks instead\n\n1. Prefer Select projection\n• Limit the result size\nAvoid service locators");

        Assert.Equal(["Avoid calling Task.Wait; await tasks instead", "Prefer Select projection", "Limit the result size"], problems);
        Assert.Empty(OllamaGuidelineSelector.ParseProblems("NONE"));
        Assert.Empty(OllamaGuidelineSelector.ParseProblems("  "));
    }

    [Theory]
    [InlineData("7, 3", 10, 6)]
    [InlineData("[2]", 10, 1)]
    [InlineData("11", 10, null)]
    [InlineData("0", 10, null)]
    [InlineData("NONE", 10, null)]
    [InlineData("none of them", 10, null)]
    public void Excerpt_IsTheFirstNumber_ConvertedToAnIndex(string answer, int count, int? expected) =>
        Assert.Equal(expected, OllamaGuidelineSelector.ParseExcerpt(answer, count));

    [Fact]
    public void Sections_AreParsedFromNumberedLines_WithinTheCatalog()
    {
        var picks = OllamaGuidelineSelector.ParseSections(
            "S12: Two queries run in parallel on the same DbContext\nS300: out of range\nS3:Blocks on an async factory\nS1: one\nS2: two", 244);

        Assert.Equal(
            [new(11, "Two queries run in parallel on the same DbContext"), new(2, "Blocks on an async factory"), new(0, "one")],
            picks);
        Assert.Empty(OllamaGuidelineSelector.ParseSections("NONE", 244));
    }

    [Fact]
    public void Prompts_NumberTheCandidatesAndSections_FromOne_AndTruncateLongExcerpts()
    {
        var hit = new KnowledgeSearchHit(Guid.NewGuid(), Guid.NewGuid(), "Efficient Querying", "Project only properties you need", new string('x', 500), "https://learn.microsoft.com/x", null, 0.6);

        var rerank = OllamaGuidelineSelector.BuildRerankPrompt("class A { }", [hit]);
        var catalog = OllamaGuidelineSelector.BuildCatalog(
            [new("ef/querying.md", "Efficient Querying", "Project only properties you need"), new("ef/dbcontext.md", "DbContext", "The DbContext lifetime")]);

        Assert.Contains("Code:\nclass A { }", rerank);
        Assert.Contains("[1] Efficient Querying › Project only properties you need\n" + new string('x', OllamaGuidelineSelector.MaxCandidateLength) + "\n", rerank);
        Assert.DoesNotContain(new string('x', OllamaGuidelineSelector.MaxCandidateLength + 1), rerank);
        Assert.Equal("S1: Efficient Querying › Project only properties you need\nS2: DbContext › The DbContext lifetime", catalog);
    }
}
