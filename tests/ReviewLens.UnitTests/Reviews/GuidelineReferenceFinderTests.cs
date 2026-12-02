using ReviewLens.Application.Knowledge;
using ReviewLens.Application.Knowledge.SearchKnowledge;
using ReviewLens.Application.Reviews;
using ReviewLens.Application.Reviews.CreateReview;

namespace ReviewLens.UnitTests.Reviews;

/// <summary>以程式碼結構產生的規範查詢檢索相關片段：RRF 合併、同章節只留一個、不含 Analyzer 規則頁；診斷引用的檢索範圍。</summary>
public sealed class GuidelineReferenceFinderTests
{

    private static readonly Guid NamingDocument = Guid.NewGuid();
    private static readonly KnowledgeSearchHit Methods = Hit(NamingDocument, "Names of Methods");
    private static readonly KnowledgeSearchHit MethodsSecondChunk = Hit(NamingDocument, "Names of Methods");
    private static readonly KnowledgeSearchHit MethodsThirdChunk = Hit(NamingDocument, "Names of Methods");
    private static readonly KnowledgeSearchHit Properties = Hit(NamingDocument, "Names of Properties");
    private static readonly KnowledgeSearchHit Exceptions = Hit(Guid.NewGuid(), "Language guidelines");

    [Fact]
    public async Task GuidelineQueries_TakeTheirFirstHit_AreFusedWithRrf_AtMostTwoPerSection_AndExcludeRulePages()
    {
        var retriever = new ScriptedRetriever(new Dictionary<string, IReadOnlyList<KnowledgeSearchHit>>
        {
            ["exceptions"] = [Exceptions, Methods],
            ["methods"] = [Methods, Properties],
            ["more methods"] = [MethodsSecondChunk],
            ["even more methods"] = [MethodsThirdChunk],
            ["properties"] = [Properties, MethodsThirdChunk],
            ["methods again"] = [Methods],
        });
        var finder = new GuidelineReferenceFinder(
            retriever, new FixedQueries("exceptions", "methods", "more methods", "even more methods", "properties", "methods again"));

        var hits = await finder.FindRelatedAsync("class A { }", topK: 6, "net8.0", CancellationToken.None);

        // 每個查詢只取第一名；Methods 是兩個查詢的第一名，分數最高；分數相同時依查詢的優先順序；同章節的第三個片段被略過。
        Assert.Equal([Methods, Exceptions, MethodsSecondChunk, Properties], hits);
        Assert.Equal(["exceptions", "methods", "more methods", "even more methods", "properties", "methods again"], retriever.Queries);
        Assert.All(retriever.Filters, f =>
        {
            Assert.Equal([GuidelineKind.DesignGuideline, GuidelineKind.CodingStyle], f!.Kinds);
            Assert.Equal("net8.0", f.TargetFramework);
            Assert.Null(f.SourcePaths);
        });
    }

    [Fact]
    public async Task WithoutRecognizableStructure_FallsBackToCodeQuery()
    {
        var retriever = new ScriptedRetriever(new Dictionary<string, IReadOnlyList<KnowledgeSearchHit>>
        {
            ["int x = 1;"] = [Methods, MethodsSecondChunk, MethodsThirdChunk, Properties],
        });
        var finder = new GuidelineReferenceFinder(retriever, new FixedQueries());

        var hits = await finder.FindRelatedAsync("int x = 1;", topK: 6, targetFramework: null, CancellationToken.None);

        Assert.Equal([Methods, MethodsSecondChunk, Properties], hits);
        Assert.Equal(["int x = 1;"], retriever.Queries);
    }

    [Fact]
    public async Task AtMostEightQueries_AreSent()
    {
        var retriever = new ScriptedRetriever([]);
        var queries = Enumerable.Range(1, 12).Select(i => $"q{i}").ToArray();

        await new GuidelineReferenceFinder(retriever, new FixedQueries(queries)).FindRelatedAsync("x", 6, null, CancellationToken.None);

        Assert.Equal(GuidelineReferenceFinder.MaxGuidelineQueries, retriever.Queries.Count);
    }

    [Theory]
    [InlineData("CA2000", "CA2000")]
    [InlineData("IDE1006", "IDE1006")]
    public void DiagnosticFilter_UsesRuleId_ForAnalyzerRules(string id, string expected)
    {
        var filter = GuidelineReferenceFinder.FilterFor(Diagnostic(id));

        Assert.Equal([expected], filter!.RuleIds);
        Assert.Null(filter.SourcePaths);
    }

    [Fact]
    public void DiagnosticFilter_PrefersTheRulesOwnDocuments()
    {
        var filter = GuidelineReferenceFinder.FilterFor(Diagnostic("RL1001", "docs/naming.md", "docs/naming.md", "docs/general.md"));

        Assert.Equal(["docs/naming.md", "docs/general.md"], filter!.SourcePaths);
        Assert.Null(filter.RuleIds);
    }

    [Theory]
    [InlineData("CS0168")]
    [InlineData("RL0001")]
    public void DiagnosticFilter_IsNull_WithoutRulePageOrOwnDocuments(string id) =>
        Assert.Null(GuidelineReferenceFinder.FilterFor(Diagnostic(id)));

    private static CodeDiagnostic Diagnostic(string id, params string[] guidelinePaths) =>
        new(id, "title", "message", ReviewLens.Domain.Reviews.FindingSeverity.Warning, 1, 1, "Test", guidelinePaths);

    private static KnowledgeSearchHit Hit(Guid document, string heading) =>
        new(Guid.NewGuid(), document, "Doc", heading, "...", "https://learn.microsoft.com/x", null, 0.5);

    private sealed class FixedQueries(params string[] queries) : IGuidelineQueryBuilder
    {
        public IReadOnlyList<string> BuildQueries(string code) => queries;
    }

    private sealed class ScriptedRetriever(Dictionary<string, IReadOnlyList<KnowledgeSearchHit>> results) : IKnowledgeRetriever
    {
        public List<string> Queries { get; } = [];

        public List<KnowledgeSearchFilter?> Filters { get; } = [];

        public Task<SearchKnowledgeResult> SearchAsync(
            string query, int topK, RetrievalStrategy? strategy, KnowledgeSearchFilter? filter, CancellationToken cancellationToken)
        {
            Queries.Add(query);
            Filters.Add(filter);
            return Task.FromResult(new SearchKnowledgeResult("Vector", [.. results.GetValueOrDefault(query, []).Take(topK)]));
        }
    }
}
