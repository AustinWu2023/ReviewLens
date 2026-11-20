using ReviewLens.Application.Knowledge;
using ReviewLens.Application.Knowledge.SearchKnowledge;
using ReviewLens.Application.Reviews;
using ReviewLens.Application.Reviews.CreateReview;
using ReviewLens.Infrastructure.Reviews;
using DomainSeverity = ReviewLens.Domain.Reviews.FindingSeverity;

namespace ReviewLens.UnitTests.Reviews;

public sealed class CreateReviewHandlerTests
{
    private static readonly KnowledgeSource Ca2000 = new("docs/ca2000.md", "https://learn.microsoft.com/dotnet/ca2000", "Reliability", "CA2000");

    [Fact]
    public async Task Diagnostics_BecomeRoslynConfirmedFindings_WithReferenceFromRuleId()
    {
        var retriever = new FakeRetriever();
        var handler = Handler([Diagnostic("CA2000", line: 5), Diagnostic("CA2000", line: 9), Diagnostic("CS0168", line: 2)], retriever);

        var review = await handler.HandleAsync(new CreateReviewCommand("A.cs", "class A {}", null), CancellationToken.None);

        Assert.Equal(ReviewStatus.Completed, review.Status);
        Assert.Equal(3, review.Findings.Count);
        Assert.All(review.Findings, f => Assert.Equal(EvidenceLevel.RoslynConfirmed, f.Evidence));

        var ca2000 = review.Findings.Where(f => f.DiagnosticId == "CA2000").ToList();
        Assert.All(ca2000, f => Assert.Equal("https://learn.microsoft.com/dotnet/ca2000", Assert.Single(f.References).Url));
        Assert.Empty(review.Findings.Single(f => f.DiagnosticId == "CS0168").References);

        // 同一個規則只查詢一次，且只在白名單對應的文件內查詢。
        var search = Assert.Single(retriever.Searches);
        Assert.Equal(["docs/ca2000.md"], search.SourcePaths);
    }

    [Fact]
    public async Task ReferenceLookupFailure_DoesNotFailTheReview()
    {
        var handler = Handler([Diagnostic("CA2000", line: 5)], new FakeRetriever(fail: true));

        var review = await handler.HandleAsync(new CreateReviewCommand("A.cs", "class A {}", null), CancellationToken.None);

        Assert.Equal(ReviewStatus.Completed, review.Status);
        Assert.Empty(Assert.Single(review.Findings).References);
        Assert.Contains("1 項規則的官方文件引用查詢失敗", review.Summary);
    }

    [Fact]
    public void Summary_CountsSeveritiesAndSkippedDiagnostics()
    {
        var summary = CreateReviewHandler.Summarize(
            new CodeAnalysisResult([Diagnostic("CS1002", 1, DomainSeverity.Error), Diagnostic("RL0001", 2)], SkippedDiagnostics: 3),
            new GuidelineReferences(new Dictionary<string, IReadOnlyList<ReviewLens.Domain.Reviews.FindingReference>>(), 0));

        Assert.Equal(
            "Roslyn 分析完成，共 2 項（Error 1、Warning 1、Info 0）。另有 3 項診斷因單檔分析缺少參考（例如其他檔案的型別）而略過。尚未接上 LLM，因此沒有 AI 建議。",
            summary);
    }

    private static CreateReviewHandler Handler(IReadOnlyList<CodeDiagnostic> diagnostics, FakeRetriever retriever) => new(
        new InMemoryReviewRepository(),
        new FakeAnalyzer(diagnostics),
        new GuidelineReferenceFinder(retriever, new FakeCatalog()),
        TimeProvider.System);

    private static CodeDiagnostic Diagnostic(string id, int line, DomainSeverity severity = DomainSeverity.Warning) =>
        new(id, $"{id} title", $"{id} message", severity, line, line, "Test", []);

    private sealed class FakeAnalyzer(IReadOnlyList<CodeDiagnostic> diagnostics) : ICodeAnalyzer
    {
        public Task<CodeAnalysisResult> AnalyzeAsync(string fileName, string code, CancellationToken cancellationToken) =>
            Task.FromResult(new CodeAnalysisResult(diagnostics, 0));
    }

    private sealed class FakeCatalog : IKnowledgeSourceCatalog
    {
        public string Revision => "test";

        public KnowledgeSource? Find(string sourcePath) => sourcePath == Ca2000.Path ? Ca2000 : null;

        public IReadOnlyList<KnowledgeSource> FindByRuleId(string ruleId) => ruleId == "CA2000" ? [Ca2000] : [];
    }

    private sealed class FakeRetriever(bool fail = false) : IKnowledgeRetriever
    {
        public List<KnowledgeSearchFilter> Searches { get; } = [];

        public Task<SearchKnowledgeResult> SearchAsync(
            string query, int topK, RetrievalStrategy? strategy, KnowledgeSearchFilter? filter, CancellationToken cancellationToken)
        {
            Searches.Add(filter!);
            if (fail)
            {
                throw new HttpRequestException("Ollama 未啟動");
            }

            var hit = new KnowledgeSearchHit(Guid.NewGuid(), Guid.NewGuid(), "CA2000", "Rule description", "...", Ca2000.LearnUrl, "CA2000", 0.8);
            return Task.FromResult(new SearchKnowledgeResult("Vector", [hit]));
        }
    }
}
