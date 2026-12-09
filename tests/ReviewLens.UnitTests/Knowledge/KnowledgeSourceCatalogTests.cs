using System.Text.RegularExpressions;
using ReviewLens.Infrastructure.Knowledge;

namespace ReviewLens.UnitTests.Knowledge;

/// <summary>檢查 datasets/microsoft-docs/sources.json 的內容是否符合計畫書 6.2 的規則。</summary>
public sealed partial class KnowledgeSourceCatalogTests
{
    private static readonly JsonKnowledgeSourceCatalog Catalog = JsonKnowledgeSourceCatalog.Load(JsonKnowledgeSourceCatalog.DefaultPath);

    [Fact]
    public void Whitelist_HasAtLeast20Documents_FromOfficialGitHubRepositoriesPinnedToFullCommitSha()
    {
        Assert.True(Catalog.Sources.Count >= 20, $"目前只有 {Catalog.Sources.Count} 份");
        Assert.Equal(["dotnet/docs", "dotnet/EntityFramework.Docs", "dotnet/AspNetCore.Docs"], Catalog.Repositories.Select(r => r.Name));
        Assert.All(Catalog.Repositories, repository =>
        {
            Assert.Equal($"https://github.com/{repository.Name}.git", repository.Url);
            Assert.Matches("^[0-9a-f]{40}$", repository.Revision);
            Assert.Matches("^[a-z-]+$", repository.Directory);
            Assert.StartsWith("CC-BY-4.0", repository.License);
        });
        Assert.Equal(Catalog.Repositories.Count, Catalog.Repositories.Select(r => r.Directory).Distinct().Count());
    }

    [Theory]
    [InlineData("dotnet/docs", "docs/", "https://learn.microsoft.com/dotnet/")]
    [InlineData("dotnet/EntityFramework.Docs", "entity-framework/", "https://learn.microsoft.com/ef/")]
    [InlineData("dotnet/AspNetCore.Docs", "aspnetcore/", "https://learn.microsoft.com/aspnet/core/")]
    public void EveryDocument_IsMarkdownInItsRepository_WithLearnUrlForCitation(string repository, string pathPrefix, string learnPrefix)
    {
        var documents = Catalog.Sources.Where(s => s.Repository == repository).ToList();

        Assert.NotEmpty(documents);
        Assert.All(documents, source =>
        {
            Assert.StartsWith(pathPrefix, source.Path);
            Assert.EndsWith(".md", source.Path);
            Assert.StartsWith(learnPrefix, source.LearnUrl);
            Assert.False(string.IsNullOrWhiteSpace(source.Category));
        });
    }

    [Fact]
    public void EveryDocument_BelongsToADeclaredRepository() =>
        Assert.All(Catalog.Sources, s => Assert.Contains(Catalog.Repositories, r => r.Name == s.Repository));

    [Fact]
    public void Load_RejectsDocumentsFromUndeclaredRepositories()
    {
        var path = Path.Combine(Path.GetTempPath(), $"sources-{Guid.NewGuid():N}.json");
        File.WriteAllText(path, """
            {
              "repositories": [{ "name": "dotnet/docs", "url": "https://github.com/dotnet/docs.git", "revision": "0", "license": "CC-BY-4.0", "directory": "dotnet-docs" }],
              "documents": [{ "repository": "someone/else", "path": "a.md", "learnUrl": "https://learn.microsoft.com/dotnet/a", "category": "Naming", "ruleId": null, "kind": "DesignGuideline" }]
            }
            """);
        try
        {
            var error = Assert.Throws<InvalidOperationException>(() => JsonKnowledgeSourceCatalog.Load(path));
            Assert.Contains("someone/else", error.Message);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Theory]
    [InlineData("\"ruleId\": null, \"kind\": \"AnalyzerRule\"")]
    [InlineData("\"ruleId\": \"CA2007\", \"kind\": \"DesignGuideline\"")]
    public void Load_RejectsKindInconsistentWithRuleId(string fields)
    {
        var error = Assert.Throws<InvalidOperationException>(() => LoadSingle(fields));
        Assert.Contains("a.md", error.Message);
    }

    [Fact]
    public void Load_RequiresKind() =>
        Assert.ThrowsAny<System.Text.Json.JsonException>(() => LoadSingle("\"ruleId\": null"));

    [Fact]
    public void Kinds_AreConsistentWithRuleIds_AndStyleDocumentsAreCodingStyle()
    {
        Assert.All(Catalog.Sources, s => Assert.Equal(s.RuleId is not null, s.Kind == ReviewLens.Application.Knowledge.GuidelineKind.AnalyzerRule));
        Assert.Equal(
            ["docs/csharp/fundamentals/coding-style/coding-conventions.md", "docs/csharp/fundamentals/coding-style/identifier-names.md", "docs/fundamentals/code-analysis/style-rules/index.md"],
            Catalog.Sources.Where(s => s.Kind == ReviewLens.Application.Knowledge.GuidelineKind.CodingStyle).Select(s => s.Path).Order().ToList());
    }

    [Fact]
    public void OnlyVersionSpecificDocuments_HaveTargetFramework() =>
        Assert.Equal(
            [("aspnetcore/performance/caching/hybrid.md", "net9.0")],
            Catalog.Sources.Where(s => s.TargetFramework is not null).Select(s => (s.Path, s.TargetFramework!)).ToList());

    private static JsonKnowledgeSourceCatalog LoadSingle(string fields)
    {
        var path = Path.Combine(Path.GetTempPath(), $"sources-{Guid.NewGuid():N}.json");
        File.WriteAllText(path, $$"""
            {
              "repositories": [{ "name": "dotnet/docs", "url": "https://github.com/dotnet/docs.git", "revision": "0", "license": "CC-BY-4.0", "directory": "dotnet-docs" }],
              "documents": [{ "repository": "dotnet/docs", "path": "a.md", "learnUrl": "https://learn.microsoft.com/dotnet/a", "category": "Naming", {{fields}} }]
            }
            """);
        try
        {
            return JsonKnowledgeSourceCatalog.Load(path);
        }
        finally
        {
            File.Delete(path);
        }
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
    public void SecurityDocuments_IncludeTheInjectionRules_SqlGuidance_AndAuthorization()
    {
        var security = Catalog.Sources.Where(s => s.Category == "Security").ToList();

        Assert.Equal(["CA2100", "CA3001", "CA3003", "CA3006"], security.Where(s => s.RuleId is not null).Select(s => s.RuleId!).Order().ToList());
        Assert.Contains(security, s => s.RuleId is null && s.Path == "docs/framework/data/adonet/secure-data-access.md");
        Assert.Contains(security, s => s.Repository == "dotnet/AspNetCore.Docs" && s.Path == "aspnetcore/mvc/security/authorization/simple.md");
    }

    [Fact]
    public void PerformanceDocuments_CoverEfCoreRelatedDataLoading() =>
        Assert.Equal(
            ["entity-framework/core/performance/efficient-querying.md", "entity-framework/core/querying/related-data/eager.md", "entity-framework/core/querying/related-data/lazy.md"],
            Catalog.Sources.Where(s => s.Repository == "dotnet/EntityFramework.Docs" && s.Category == "Performance").Select(s => s.Path).Order().ToList());

    [Fact]
    public void EveryReviewLensRule_CitesWhitelistedDocuments() =>
        Assert.All(
            ReviewLens.Infrastructure.Reviews.Analysis.ReviewLensRules.GuidelinePaths.SelectMany(rule => rule.Value),
            path => Assert.NotNull(Catalog.Find(path)));

    [Fact]
    public void DependencyInjectionDocuments_CoverServiceLifetimes_DbContextLifetime_AndMiddleware() =>
        Assert.Equal(
            [
                "aspnetcore/fundamentals/middleware/write.md", "docs/core/extensions/dependency-injection/guidelines.md",
                "docs/core/extensions/dependency-injection/service-lifetimes.md", "docs/core/extensions/scoped-service.md",
                "entity-framework/core/dbcontext-configuration/index.md",
            ],
            Catalog.Sources.Where(s => s.Category == "DependencyInjection").Select(s => s.Path).Order().ToList());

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
