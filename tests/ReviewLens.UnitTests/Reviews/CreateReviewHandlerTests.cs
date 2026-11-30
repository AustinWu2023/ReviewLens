using ReviewLens.Application.Knowledge;
using ReviewLens.Application.Knowledge.SearchKnowledge;
using ReviewLens.Application.Reviews;
using ReviewLens.Application.Reviews.CreateReview;
using ReviewLens.Infrastructure.Reviews;
using DomainSeverity = ReviewLens.Domain.Reviews.FindingSeverity;

namespace ReviewLens.UnitTests.Reviews;

public sealed class CreateReviewHandlerTests
{
    private static readonly KnowledgeSource Guideline = new("docs/naming.md", "https://learn.microsoft.com/dotnet/naming", "Naming", null);
    private static readonly KnowledgeSource Ca2000 = new("docs/ca2000.md", "https://learn.microsoft.com/dotnet/ca2000", "Reliability", "CA2000");
    private static readonly CreateReviewCommand Command = new("A.cs", "line1\nline2\nline3\nline4\nline5\nline6\nline7\nline8\nline9", null);

    [Fact]
    public async Task Diagnostics_BecomeRoslynConfirmedFindings_WithReferenceFromRuleId()
    {
        var retriever = new FakeRetriever();
        var handler = Handler([Diagnostic("CA2000", line: 5), Diagnostic("CA2000", line: 9), Diagnostic("CS0168", line: 2)], retriever);

        var review = await handler.HandleAsync(Command, CancellationToken.None);

        Assert.Equal(ReviewStatus.Completed, review.Status);
        Assert.Equal(3, review.Findings.Count);
        Assert.All(review.Findings, f => Assert.Equal(EvidenceLevel.RoslynConfirmed, f.Evidence));
        Assert.All(review.Findings.Where(f => f.DiagnosticId == "CA2000"), f => Assert.Equal(Ca2000.LearnUrl, Assert.Single(f.References).Url));
        Assert.Empty(review.Findings.Single(f => f.DiagnosticId == "CS0168").References);
        Assert.Null(review.ModelName);
        Assert.EndsWith("未設定 LLM，因此沒有 AI 建議。", review.Summary);

        // 同一個規則只查詢一次，且只在白名單對應的文件內查詢。
        var search = Assert.Single(retriever.Filters);
        Assert.Equal(["docs/ca2000.md"], search!.SourcePaths);
    }

    [Fact]
    public async Task ReferenceLookupFailure_DoesNotFailTheReview()
    {
        var handler = Handler([Diagnostic("CA2000", line: 5)], new FakeRetriever(fail: true));

        var review = await handler.HandleAsync(Command, CancellationToken.None);

        Assert.Equal(ReviewStatus.Completed, review.Status);
        Assert.Empty(Assert.Single(review.Findings).References);
        Assert.Contains("1 項規則的官方文件引用查詢失敗", review.Summary);
    }

    [Fact]
    public async Task Advice_AddsSuggestionsAndDeterministicNoteAndModelName()
    {
        var advisor = new FakeAdvisor(_ => new ReviewAdvice([new DiagnosticSuggestion("D1", "用 using 宣告。")],
            [new AdvisedFinding(8, 8, "Error", "Design", "職責過多", "拆成兩個方法", ["E1"])]),
            allowFindings: true);
        var handler = Handler([Diagnostic("CA2000", line: 5)], new FakeRetriever(), advisor);

        var review = await handler.HandleAsync(Command, CancellationToken.None);

        Assert.Equal("qwen-test", review.ModelName);
        Assert.Equal("用 using 宣告。", review.Findings[0].Suggestion);
        Assert.Equal(EvidenceLevel.RoslynConfirmed, review.Findings[0].Evidence);

        var ai = review.Findings[1];
        Assert.Equal(EvidenceLevel.NeedsHumanReview, ai.Evidence); // 沒有 embedder，引用無法確認
        Assert.Equal(FindingSeverity.Warning, ai.Severity);         // AI 建議最高 Warning
        Assert.Contains("AI（qwen-test）已為 1 項已確認診斷提供改善建議。", review.Summary);
        Assert.Contains("與內容無關的引用 1 個", review.Summary);

        // 診斷引用的片段放在最前面，代號從 E1 開始。
        Assert.Equal("E1", advisor.LastRequest!.Evidence[0].Label);
        Assert.Equal("D1", advisor.LastRequest.Diagnostics[0].Label);
    }

    [Fact]
    public async Task RuleSuggestions_AreUsedDirectly_AndOnlyOtherDiagnosticsGoToTheModel()
    {
        var advisor = new FakeAdvisor(_ => new ReviewAdvice([new DiagnosticSuggestion("D1", "用 using 宣告。")], []));
        var ruled = Diagnostic("RL2003", 3) with { Suggestion = "將 'var' 改為明確型別。" };
        var handler = Handler([ruled, Diagnostic("CA2000", 5)], new FakeRetriever(), advisor);

        var review = await handler.HandleAsync(Command, CancellationToken.None);

        var sent = Assert.Single(advisor.LastRequest!.Diagnostics);
        Assert.Equal(("D1", "CA2000"), (sent.Label, sent.Diagnostic.Id));
        Assert.Equal("將 'var' 改為明確型別。", review.Findings.Single(f => f.DiagnosticId == "RL2003").Suggestion);
        Assert.Equal("用 using 宣告。", review.Findings.Single(f => f.DiagnosticId == "CA2000").Suggestion);
        Assert.Contains("1 項診斷由規則直接提供修正方式。AI（qwen-test）已為 1 項已確認診斷提供改善建議。", review.Summary);
    }

    [Fact]
    public async Task AllDiagnosticsWithRuleSuggestions_DoNotCallAdvisor()
    {
        var advisor = new FakeAdvisor(_ => throw new InvalidOperationException("不應呼叫"));
        var ruled = Diagnostic("RL2003", 3) with { Suggestion = "將 'var' 改為明確型別。" };

        var review = await Handler([ruled], new FakeRetriever(), advisor).HandleAsync(Command, CancellationToken.None);

        Assert.Null(review.ModelName);
        Assert.Equal("將 'var' 改為明確型別。", Assert.Single(review.Findings).Suggestion);
        Assert.EndsWith("1 項診斷由規則直接提供修正方式。不需 AI 提供改善建議。", review.Summary);
    }

    [Fact]
    public async Task AdditionalFindings_AreDiscarded_WhenAdvisorDoesNotAllowThem()
    {
        var advisor = new FakeAdvisor(_ => new ReviewAdvice([], [new AdvisedFinding(8, 8, "Info", "Design", "x", null, [])]), allowFindings: false);

        var review = await Handler([], new FakeRetriever(), advisor).HandleAsync(Command, CancellationToken.None);

        Assert.Empty(review.Findings);
    }

    [Fact]
    public async Task NoDiagnostics_DoesNotCallAdvisor_WhenAdditionalFindingsAreDisabled()
    {
        var advisor = new FakeAdvisor(_ => throw new InvalidOperationException("不應呼叫"));

        var review = await Handler([], new FakeRetriever(), advisor).HandleAsync(Command, CancellationToken.None);

        Assert.Null(review.ModelName);
        Assert.EndsWith("沒有已確認診斷，不需 AI 提供改善建議。", review.Summary);
    }

    [Fact]
    public async Task FormatError_KeepsRoslynResults()
    {
        var advisor = new FakeAdvisor(_ => throw new ReviewAdviceFormatException("bad json"));

        var review = await Handler([Diagnostic("CA2000", 5)], new FakeRetriever(), advisor).HandleAsync(Command, CancellationToken.None);

        Assert.Single(review.Findings);
        Assert.Null(review.ModelName);
        Assert.EndsWith("AI（qwen-test）回應格式錯誤，已略過 AI 建議。", review.Summary);
    }

    [Fact]
    public async Task Timeout_KeepsRoslynResults()
    {
        // HttpClient 逾時會丟出 TaskCanceledException，但不是使用者取消。
        var advisor = new FakeAdvisor(_ => throw new TaskCanceledException("timeout"));

        var review = await Handler([Diagnostic("CA2000", 5)], new FakeRetriever(), advisor).HandleAsync(Command, CancellationToken.None);

        Assert.Equal(ReviewStatus.Completed, review.Status);
        Assert.EndsWith("AI（qwen-test）呼叫失敗（逾時或無法連線），已略過 AI 建議。", review.Summary);
    }

    [Fact]
    public async Task UserCancellation_IsNotSwallowed()
    {
        using var cts = new CancellationTokenSource();
        var advisor = new FakeAdvisor(_ =>
        {
            cts.Cancel();
            throw new OperationCanceledException(cts.Token);
        });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            Handler([Diagnostic("CA2000", 5)], new FakeRetriever(), advisor).HandleAsync(Command, cts.Token));
    }

    [Fact]
    public async Task LongCode_IsNotSentToTheModel()
    {
        var advisor = new FakeAdvisor(_ => throw new InvalidOperationException("不應呼叫"));
        var command = Command with { Code = new string('x', CreateReviewHandler.MaxCodeLengthForAdvice + 1) };

        var review = await Handler([Diagnostic("CA2000", 5)], new FakeRetriever(), advisor).HandleAsync(command, CancellationToken.None);

        Assert.Contains("未請 AI 提供建議", review.Summary);
    }

    [Fact]
    public async Task CodeLengthLimit_ComesFromTheAdvisor()
    {
        var advisor = new FakeAdvisor(_ => new ReviewAdvice([], []), maxCodeLength: 100);
        var command = Command with { Code = new string('x', 101) };

        var review = await Handler([Diagnostic("CA2000", 5)], new FakeRetriever(), advisor).HandleAsync(command, CancellationToken.None);

        Assert.Contains("程式碼超過 100 字元", review.Summary);
        Assert.Null(advisor.LastRequest);
    }

    [Fact]
    public async Task ChangedLines_KeepOnlyDiagnosticsOnChangedLines_AndOnlySendThoseToLlm()
    {
        var retriever = new FakeRetriever();
        var advisor = new FakeAdvisor(_ => new ReviewAdvice([new DiagnosticSuggestion("D1", "用 using 宣告。")], []));
        var multiLine = new CodeDiagnostic("RL0001", "t", "m", DomainSeverity.Warning, 6, 8, "Async", []);
        var handler = Handler([Diagnostic("CS0168", 2), Diagnostic("CA2000", 5), multiLine, Diagnostic("CA2000", 9)], retriever, advisor);

        var review = await handler.HandleAsync(Command with { ChangedLines = [new(4, 5), new(8, 8)] }, CancellationToken.None);

        // 第 5 行在異動範圍內；第 6～8 行的診斷與第 8 行重疊；第 2、9 行沒有異動。
        Assert.Equal([5, 6], review.Findings.Select(f => f.StartLine));
        Assert.Equal("用 using 宣告。", review.Findings[0].Suggestion);
        Assert.Equal(["D1", "D2"], advisor.LastRequest!.Diagnostics.Select(d => d.Label));
        Assert.Equal([5, 6], advisor.LastRequest.Diagnostics.Select(d => d.Diagnostic.StartLine));
        Assert.StartsWith("Roslyn 分析完成，共 2 項（Error 0、Warning 2、Info 0）。只審查異動的 3 行（2 段），未異動行上的 2 項診斷已略過。", review.Summary);
    }

    [Fact]
    public async Task ChangedLines_WithoutDiagnosticsInRange_DoNotCallLlm()
    {
        var advisor = new FakeAdvisor(_ => throw new InvalidOperationException("不應呼叫 LLM"));
        var handler = Handler([Diagnostic("CA2000", 9)], new FakeRetriever(), advisor);

        var review = await handler.HandleAsync(Command with { ChangedLines = [new(1, 3)] }, CancellationToken.None);

        Assert.Empty(review.Findings);
        Assert.Null(advisor.LastRequest);
        Assert.Contains("未異動行上的 1 項診斷已略過", review.Summary);
    }

    [Fact]
    public async Task ChangedLines_DiscardAdditionalAiFindingsOutsideChangedLines()
    {
        var advisor = new FakeAdvisor(_ => new ReviewAdvice([],
            [
                new AdvisedFinding(3, 3, "Info", "Design", "在異動範圍內", null, []),
                new AdvisedFinding(8, 8, "Info", "Design", "不在異動範圍內", null, []),
            ]),
            allowFindings: true);
        var handler = Handler([], new FakeRetriever(), advisor);

        var review = await handler.HandleAsync(Command with { ChangedLines = [new(2, 4)] }, CancellationToken.None);

        Assert.Equal(["在異動範圍內"], review.Findings.Select(f => f.Message));
    }

    [Fact]
    public async Task Trace_RecordsEvidenceSentToLlm_WithSource()
    {
        var advisor = new FakeAdvisor(_ => new ReviewAdvice([new DiagnosticSuggestion("D1", "用 using 宣告。")], []));
        var trace = new ReviewTrace();

        await Handler([Diagnostic("CA2000", 5)], new FakeRetriever(related: true), advisor).HandleAsync(Command, trace, CancellationToken.None);

        Assert.True(trace.AdviceRequested);
        Assert.Equal(2, trace.Evidence.Count);
        Assert.Equal("String data", trace.Evidence[1].Heading);
        Assert.Equal(advisor.LastRequest!.Evidence.Select(e => e.Label), trace.Evidence.Select(e => e.Label));
        Assert.Equal(advisor.LastRequest.Evidence.Select(e => e.Hit.ChunkId), trace.Evidence.Select(e => e.ChunkId));
        Assert.Equal(advisor.LastRequest.Evidence.Select(e => e.Hit.Content), trace.Evidence.Select(e => e.Content));
        Assert.Equal(EvidenceSource.Diagnostic, trace.Evidence[0].Source);
        Assert.All(trace.Evidence.Skip(1), e => Assert.Equal(EvidenceSource.Related, e.Source));
    }

    [Fact]
    public async Task Trace_IsEmpty_WhenLlmIsNotCalled()
    {
        var trace = new ReviewTrace();

        await Handler([], new FakeRetriever(), new FakeAdvisor(_ => throw new InvalidOperationException())).HandleAsync(Command, trace, CancellationToken.None);

        Assert.False(trace.AdviceRequested);
        Assert.Empty(trace.Evidence);
    }

    [Fact]
    public void Summary_CountsSeveritiesAndSkippedDiagnostics()
    {
        var summary = CreateReviewHandler.Summarize(
            new CodeAnalysisResult([Diagnostic("CS1002", 1, DomainSeverity.Error), Diagnostic("RL0001", 2)], SkippedDiagnostics: 3, Declarations: []),
            new GuidelineReferences(new Dictionary<string, IReadOnlyList<KnowledgeSearchHit>>(), 0),
            "AI。");

        Assert.Equal(
            "Roslyn 分析完成，共 2 項（Error 1、Warning 1、Info 0）。另有 3 項診斷因單檔分析缺少參考（例如其他檔案的型別、Source Generator 產生的程式碼）而略過。AI。",
            summary);
    }

    private static CreateReviewHandler Handler(IReadOnlyList<CodeDiagnostic> diagnostics, FakeRetriever retriever, IReviewAdvisor? advisor = null) => new(
        new InMemoryReviewRepository(),
        new FakeAnalyzer(diagnostics),
        new GuidelineReferenceFinder(retriever, new FakeCatalog()),
        new CitationVerifier(),
        TimeProvider.System,
        advisor);

    private static CodeDiagnostic Diagnostic(string id, int line, DomainSeverity severity = DomainSeverity.Warning) =>
        new(id, $"{id} title", $"{id} message", severity, line, line, "Test", []);

    private sealed class FakeAnalyzer(IReadOnlyList<CodeDiagnostic> diagnostics) : ICodeAnalyzer
    {
        public Task<CodeAnalysisResult> AnalyzeAsync(string fileName, string code, CancellationToken cancellationToken) =>
            Task.FromResult(new CodeAnalysisResult(diagnostics, 0, []));
    }

    private sealed class FakeAdvisor(
        Func<ReviewAdviceRequest, ReviewAdvice> respond, bool allowFindings = false, int maxCodeLength = CreateReviewHandler.MaxCodeLengthForAdvice) : IReviewAdvisor
    {
        public ReviewAdviceRequest? LastRequest { get; private set; }

        public string ModelName => "qwen-test";

        public bool AllowsAdditionalFindings => allowFindings;

        public int MaxCodeLength => maxCodeLength;

        public Task<ReviewAdvice> AdviseAsync(ReviewAdviceRequest request, CancellationToken cancellationToken)
        {
            LastRequest = request;
            return Task.FromResult(respond(request));
        }
    }

    private sealed class FakeCatalog : IKnowledgeSourceCatalog
    {
        public IReadOnlyList<KnowledgeRepository> Repositories => [];

        public IReadOnlyCollection<KnowledgeSource> Sources => [Ca2000, Guideline];

        public KnowledgeSource? Find(string sourcePath) => sourcePath == Ca2000.Path ? Ca2000 : null;

        public IReadOnlyList<KnowledgeSource> FindByRuleId(string ruleId) => ruleId == "CA2000" ? [Ca2000] : [];
    }

    private sealed class FakeRetriever(bool fail = false, bool related = false) : IKnowledgeRetriever
    {
        public List<KnowledgeSearchFilter?> Filters { get; } = [];

        public Task<SearchKnowledgeResult> SearchAsync(
            string query, int topK, RetrievalStrategy? strategy, KnowledgeSearchFilter? filter, CancellationToken cancellationToken)
        {
            // 診斷引用只在規則對應的文件內查詢；相關規範只在一般規範文件內查詢（不含 CA 規則頁）。
            var forDiagnostic = filter?.SourcePaths?.Contains(Ca2000.Path) == true;
            if (forDiagnostic)
            {
                Filters.Add(filter);
            }

            if (fail)
            {
                throw new HttpRequestException("Ollama 未啟動");
            }

            var hit = new KnowledgeSearchHit(Guid.NewGuid(), Guid.NewGuid(), "CA2000", "Rule description", "...", Ca2000.LearnUrl, "CA2000", 0.8);
            var relatedHit = new KnowledgeSearchHit(Guid.NewGuid(), Guid.NewGuid(), "Coding conventions", "String data", "...", "https://learn.microsoft.com/x", null, 0.6);
            return Task.FromResult(new SearchKnowledgeResult("Vector", forDiagnostic ? [hit] : related ? [relatedHit] : []));
        }
    }
}
