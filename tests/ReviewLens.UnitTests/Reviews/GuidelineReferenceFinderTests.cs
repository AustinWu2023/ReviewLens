using ReviewLens.Application.Knowledge;
using ReviewLens.Application.Knowledge.SearchKnowledge;
using ReviewLens.Application.Reviews;
using ReviewLens.Application.Reviews.CreateReview;

namespace ReviewLens.UnitTests.Reviews;

/// <summary>以程式碼結構產生的規範查詢檢索相關片段：RRF 合併、同章節只留一個、不含 CA 規則頁。</summary>
public sealed class GuidelineReferenceFinderTests
{
    private static readonly KnowledgeSource Naming = new("docs/naming.md", "https://learn.microsoft.com/dotnet/naming", "Naming", null);
    private static readonly KnowledgeSource Ca1031 = new("docs/ca1031.md", "https://learn.microsoft.com/dotnet/ca1031", "Design", "CA1031");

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
            retriever, new Catalog(), new FixedQueries("exceptions", "methods", "more methods", "even more methods", "properties", "methods again"));

        var hits = await finder.FindRelatedAsync("class A { }", topK: 6, CancellationToken.None);

        // 每個查詢只取第一名；Methods 是兩個查詢的第一名，分數最高；分數相同時依查詢的優先順序；同章節的第三個片段被略過。
        Assert.Equal([Methods, Exceptions, MethodsSecondChunk, Properties], hits);
        Assert.Equal(["exceptions", "methods", "more methods", "even more methods", "properties", "methods again"], retriever.Queries);
        Assert.All(retriever.Filters, f => Assert.Equal([Naming.Path], f!.SourcePaths));
    }

    [Fact]
    public async Task WithoutRecognizableStructure_FallsBackToCodeQuery()
    {
        var retriever = new ScriptedRetriever(new Dictionary<string, IReadOnlyList<KnowledgeSearchHit>>
        {
            ["int x = 1;"] = [Methods, MethodsSecondChunk, MethodsThirdChunk, Properties],
        });
        var finder = new GuidelineReferenceFinder(retriever, new Catalog(), new FixedQueries());

        var hits = await finder.FindRelatedAsync("int x = 1;", topK: 6, CancellationToken.None);

        Assert.Equal([Methods, MethodsSecondChunk, Properties], hits);
        Assert.Equal(["int x = 1;"], retriever.Queries);
    }

    [Fact]
    public async Task AtMostEightQueries_AreSent()
    {
        var retriever = new ScriptedRetriever([]);
        var queries = Enumerable.Range(1, 12).Select(i => $"q{i}").ToArray();

        await new GuidelineReferenceFinder(retriever, new Catalog(), new FixedQueries(queries)).FindRelatedAsync("x", 6, CancellationToken.None);

        Assert.Equal(GuidelineReferenceFinder.MaxGuidelineQueries, retriever.Queries.Count);
    }

    private static KnowledgeSearchHit Hit(Guid document, string heading) =>
        new(Guid.NewGuid(), document, "Doc", heading, "...", "https://learn.microsoft.com/x", null, 0.5);

    private sealed class FixedQueries(params string[] queries) : IGuidelineQueryBuilder
    {
        public IReadOnlyList<string> BuildQueries(string code) => queries;
    }

    private sealed class Catalog : IKnowledgeSourceCatalog
    {
        public IReadOnlyList<KnowledgeRepository> Repositories => [];

        public IReadOnlyCollection<KnowledgeSource> Sources => [Naming, Ca1031];

        public KnowledgeSource? Find(string sourcePath) => Sources.FirstOrDefault(s => s.Path == sourcePath);

        public IReadOnlyList<KnowledgeSource> FindByRuleId(string ruleId) => Sources.Where(s => s.RuleId == ruleId).ToList();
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
