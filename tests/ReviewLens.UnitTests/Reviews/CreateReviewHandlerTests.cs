using ReviewLens.Application.Knowledge;
using ReviewLens.Application.Knowledge.SearchKnowledge;
using ReviewLens.Application.Reviews;
using ReviewLens.Application.Reviews.CreateReview;
using ReviewLens.Infrastructure.Reviews;
using DomainSeverity = ReviewLens.Domain.Reviews.FindingSeverity;

namespace ReviewLens.UnitTests.Reviews;

public sealed class CreateReviewHandlerTests
{
    private const string Ca2000Url = "https://learn.microsoft.com/dotnet/ca2000";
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
        Assert.All(review.Findings.Where(f => f.DiagnosticId == "CA2000"), f => Assert.Equal(Ca2000Url, Assert.Single(f.References).Url));
        Assert.Empty(review.Findings.Single(f => f.DiagnosticId == "CS0168").References);
        Assert.Null(review.ModelName);
        Assert.EndsWith("未設定 LLM，因此沒有 AI 建議。", review.Summary);

        // 同一個規則只查詢一次，且只在規則編號相同的規則頁內查詢；編譯器錯誤（CS0168）沒有規則頁，不查詢。
        var search = Assert.Single(retriever.Filters);
        Assert.Equal(["CA2000"], search!.RuleIds);
        Assert.Null(search.SourcePaths);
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
    public async Task RequestCanEnableAdditionalFindings_WhenServerDefaultIsOff()
    {
        var advisor = new FakeAdvisor(_ => new ReviewAdvice([], [new AdvisedFinding(8, 8, "Info", "Design", "x", null, [])]), allowFindings: false);

        var review = await Handler([], new FakeRetriever(), advisor)
            .HandleAsync(Command with { AdditionalFindings = true }, CancellationToken.None);

        Assert.True(advisor.LastRequest!.AllowAdditionalFindings);
        Assert.Equal(EvidenceLevel.NeedsHumanReview, Assert.Single(review.Findings).Evidence);
    }

    [Fact]
    public async Task RequestCanDisableAdditionalFindings_WhenServerDefaultIsOn()
    {
        var advisor = new FakeAdvisor(_ => new ReviewAdvice([new DiagnosticSuggestion("D1", "用 using 宣告。")],
            [new AdvisedFinding(8, 8, "Info", "Design", "x", null, [])]), allowFindings: true);

        var review = await Handler([Diagnostic("CA2000", line: 5)], new FakeRetriever(), advisor)
            .HandleAsync(Command with { AdditionalFindings = false }, CancellationToken.None);

        Assert.False(advisor.LastRequest!.AllowAdditionalFindings);
        Assert.Equal("CA2000", Assert.Single(review.Findings).DiagnosticId);
    }

    [Fact]
    public async Task RequestWithoutDiagnostics_DoesNotCallAdvisor_WhenRequestDisablesAdditionalFindings()
    {
        var advisor = new FakeAdvisor(_ => throw new InvalidOperationException("不應呼叫"), allowFindings: true);

        var review = await Handler([], new FakeRetriever(), advisor)
            .HandleAsync(Command with { AdditionalFindings = false }, CancellationToken.None);

        Assert.Null(review.ModelName);
    }

    [Fact]
    public async Task BatchAdditionalFindings_AppliesToEveryFile()
    {
        var advisor = new FakeAdvisor(_ => new ReviewAdvice([], []), allowFindings: false);
        var handler = Handler([], new FakeRetriever(related: true), advisor);

        var reviews = await handler.HandleAsync(
            new CreateReviewBatchCommand([new ReviewFileInput("A.cs", Command.Code)], null, AdditionalFindings: true), traces: null, CancellationToken.None);

        Assert.True(advisor.LastRequest!.AllowAdditionalFindings);
        Assert.Contains("AI 規範檢查沒有發現其他問題。", Assert.Single(reviews).Summary);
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
    public async Task SelectedGuidelines_AreAppendedAfterRelatedEvidence_OnlyWhenAdditionalFindingsAreAllowed()
    {
        var withFindings = new FakeAdvisor(_ => new ReviewAdvice([new DiagnosticSuggestion("D1", "用 using 宣告。")], []), allowFindings: true);
        var withoutFindings = new FakeAdvisor(_ => new ReviewAdvice([new DiagnosticSuggestion("D1", "用 using 宣告。")], []));
        var selector = new FakeSelector();
        var trace = new ReviewTrace();

        await Handler([Diagnostic("CA2000", 5)], new FakeRetriever(related: true), withFindings, selector).HandleAsync(Command, trace, CancellationToken.None);
        await Handler([Diagnostic("CA2000", 5)], new FakeRetriever(related: true), withoutFindings, selector).HandleAsync(Command, CancellationToken.None);

        Assert.Equal(
            [EvidenceSource.Diagnostic, EvidenceSource.Related, EvidenceSource.Selected, EvidenceSource.Selected],
            trace.Evidence.Select(e => e.Source));
        Assert.Equal(["E1", "E2", "E3", "E4"], withFindings.LastRequest!.Evidence.Select(e => e.Label));
        Assert.Equal(2, withoutFindings.LastRequest!.Evidence.Count);
        Assert.Equal(1, selector.Calls);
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
            "Roslyn 分析完成，共 2 項（Error 1、Warning 1、Info 0）。另有 3 項診斷因缺少參考（例如沒有一起提交的其他檔案的型別、Source Generator 產生的程式碼）而略過。AI。",
            summary);
    }

    private static readonly CreateReviewBatchCommand Batch = new(
        [
            new ReviewFileInput("A.cs", "line1\nline2\nline3\nline4\nline5"),
            new ReviewFileInput("B.cs", "line1\nline2\nline3\nline4\nline5", [new ChangedLineRange(1, 3)]),
        ],
        "net10.0");

    [Fact]
    public async Task Batch_AnalyzesAllFilesTogether_AndCreatesOneReviewPerFile()
    {
        var analyzer = new FakeAnalyzer([Diagnostic("CA2000", line: 2), Diagnostic("CA1822", line: 5)]);
        var handler = Handler([], new FakeRetriever(), analyzer: analyzer);

        var reviews = await handler.HandleAsync(Batch, traces: null, CancellationToken.None);

        // 只呼叫一次分析器，所有檔案一起分析。
        var together = Assert.Single(analyzer.AnalyzedTogether);
        Assert.Equal(["A.cs", "B.cs"], together.Select(f => f.FileName));

        Assert.Equal(["A.cs", "B.cs"], reviews.Select(r => r.FileName));
        Assert.Equal(2, reviews.Select(r => r.Id).Distinct().Count());
        Assert.All(reviews, r => Assert.Equal("net10.0", r.TargetFramework));
        Assert.All(reviews, r => Assert.Equal(ReviewStatus.Completed, r.Status));

        // 異動行只套用在指定的檔案上。
        Assert.Equal(2, reviews[0].Findings.Count);
        Assert.Equal("CA2000", Assert.Single(reviews[1].Findings).DiagnosticId);
        Assert.Contains("只審查異動的 3 行", reviews[1].Summary);
        Assert.DoesNotContain("只審查異動", reviews[0].Summary);
    }

    [Fact]
    public async Task ProjectSettings_ArePassedToTheAnalyzer_AndNotedInTheSummary()
    {
        var settings = ProjectSettings.From("<Project><PropertyGroup><Nullable>enable</Nullable></PropertyGroup></Project>", "[*.cs]");
        var analyzer = new FakeAnalyzer([Diagnostic("CA2000", line: 2)]);
        var handler = Handler([], new FakeRetriever(), analyzer: analyzer);

        var single = await handler.HandleAsync(new CreateReviewCommand("A.cs", "line1\nline2", "net10.0", Settings: settings), CancellationToken.None);
        var batch = await handler.HandleAsync(Batch with { Settings = settings }, traces: null, CancellationToken.None);
        var withoutSettings = await handler.HandleAsync(Batch, traces: null, CancellationToken.None);

        Assert.Equal([settings, settings, null], analyzer.ReceivedSettings);
        Assert.Contains("已套用專案設定（.csproj：Nullable enable；.editorconfig）。", single.Summary);
        Assert.All(batch, r => Assert.Contains("已套用專案設定", r.Summary));
        Assert.All(withoutSettings, r => Assert.DoesNotContain("已套用專案設定", r.Summary));
    }

    [Fact]
    public async Task Batch_AsksTheAdvisorForEachFile()
    {
        var files = new List<string>();
        var advisor = new FakeAdvisor(request =>
        {
            files.Add(request.FileName);
            return new ReviewAdvice([new DiagnosticSuggestion("D1", $"{request.FileName} 的建議")], []);
        });
        var handler = Handler([Diagnostic("CA2000", line: 2)], new FakeRetriever(), advisor);

        var reviews = await handler.HandleAsync(Batch, traces: null, CancellationToken.None);

        Assert.Equal(["A.cs", "B.cs"], files);
        Assert.Equal("A.cs 的建議", reviews[0].Findings[0].Suggestion);
        Assert.Equal("B.cs 的建議", reviews[1].Findings[0].Suggestion);
    }

    [Fact]
    public async Task Batch_WithTraces_RecordsEachFileSeparately()
    {
        var advisor = new FakeAdvisor(_ => new ReviewAdvice([], []));
        var handler = Handler([Diagnostic("CA2000", line: 2)], new FakeRetriever(), advisor);
        ReviewTrace[] traces = [new(), new()];

        await handler.HandleAsync(Batch, traces, CancellationToken.None);

        Assert.All(traces, trace => Assert.NotEmpty(trace.Evidence));
    }

    [Fact]
    public async Task Batch_WithWrongNumberOfTraces_Throws()
    {
        var handler = Handler([], new FakeRetriever());

        await Assert.ThrowsAsync<ArgumentException>(() => handler.HandleAsync(Batch, [new ReviewTrace()], CancellationToken.None));
    }

    [Fact]
    public async Task SuggestionCodeThatCannotCompile_IsRemoved_AndNoted()
    {
        var advisor = new FakeAdvisor(_ => new ReviewAdvice(
            [new DiagnosticSuggestion("D1", "`new DbParameter()`"), new DiagnosticSuggestion("D2", "用 using 宣告。")],
            [new AdvisedFinding(8, 8, "Warning", "Design", "職責過多", "`x.Missing()`", [])]),
            allowFindings: true);
        var verifier = new FakeCodeVerifier(s => s.Suggestion.StartsWith('`') ? "無法編譯" : null);
        var trace = new ReviewTrace();
        var handler = Handler([Diagnostic("CA2100", 3), Diagnostic("CA2000", 5)], new FakeRetriever(), advisor, codeVerifier: verifier);

        var review = await handler.HandleAsync(Command, trace, CancellationToken.None);

        // 診斷保留，只是沒有建議；AI 額外問題保留問題本身。
        Assert.Null(review.Findings.Single(f => f.DiagnosticId == "CA2100").Suggestion);
        Assert.Equal("用 using 宣告。", review.Findings.Single(f => f.DiagnosticId == "CA2000").Suggestion);
        var ai = review.Findings.Single(f => f.Message == "職責過多");
        Assert.Null(ai.Suggestion);
        Assert.Contains("已略過 2 項程式碼無法編譯的 AI 建議", review.Summary);

        // 診斷建議以診斷所在的行確認。
        Assert.Equal([3, 5, 8], verifier.Checked.Select(s => s.Line));
        Assert.Equal(
            [(-1, 3, "CA2100"), (0, 8, "Design")],
            trace.AdviceRejections.Where(r => r.Reason == "InvalidSuggestionCode").Select(r => (r.FindingIndex, r.StartLine, r.Category)));
    }

    private static CreateReviewHandler Handler(
        IReadOnlyList<CodeDiagnostic> diagnostics, FakeRetriever retriever, IReviewAdvisor? advisor = null, FakeSelector? selector = null,
        FakeAnalyzer? analyzer = null, ISuggestionCodeVerifier? codeVerifier = null) => new(
        new InMemoryReviewRepository(),
        analyzer ?? new FakeAnalyzer(diagnostics),
        new GuidelineReferenceFinder(retriever, selector: selector, sectionCatalog: selector),
        new CitationVerifier(),
        TimeProvider.System,
        advisor,
        codeVerifier);

    private static CodeDiagnostic Diagnostic(string id, int line, DomainSeverity severity = DomainSeverity.Warning) =>
        new(id, $"{id} title", $"{id} message", severity, line, line, "Test", []);

    /// <summary>每種方式都挑第一個候選；章節目錄只有相關片段的章節（FakeRetriever 的 String data）。</summary>
    private sealed class FakeSelector : IGuidelineSelector, IGuidelineSectionCatalog
    {
        public int Calls { get; private set; }

        public Task<IReadOnlyList<string>> DescribeProblemsAsync(string code, CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult<IReadOnlyList<string>>(["Use string interpolation"]);
        }

        public Task<int?> PickExcerptAsync(string code, IReadOnlyList<KnowledgeSearchHit> candidates, CancellationToken cancellationToken) =>
            Task.FromResult<int?>(0);

        public Task<IReadOnlyList<SectionPick>> PickSectionsAsync(string code, IReadOnlyList<GuidelineSection> sections, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<SectionPick>>([new SectionPick(0, "Concatenates strings")]);

        public Task<IReadOnlyList<GuidelineSection>> ListSectionsAsync(KnowledgeSearchFilter? filter, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<GuidelineSection>>([new GuidelineSection("docs/coding-conventions.md", "Coding conventions", "String data")]);
    }

    private sealed class FakeAnalyzer(IReadOnlyList<CodeDiagnostic> diagnostics) : ICodeAnalyzer
    {
        public Task<CodeAnalysisResult> AnalyzeAsync(string fileName, string code, CancellationToken cancellationToken) =>
            Task.FromResult(new CodeAnalysisResult(diagnostics, 0, []));

        /// <summary>每個檔案都回傳同樣的診斷；記錄收到的檔案，確認是一起分析的。</summary>
        public Task<IReadOnlyList<CodeAnalysisResult>> AnalyzeAsync(IReadOnlyList<SourceFile> files, ProjectSettings? settings, CancellationToken cancellationToken)
        {
            AnalyzedTogether.Add(files);
            ReceivedSettings.Add(settings);
            return Task.FromResult<IReadOnlyList<CodeAnalysisResult>>(files.Select(_ => new CodeAnalysisResult(diagnostics, 0, [])).ToList());
        }

        public List<IReadOnlyList<SourceFile>> AnalyzedTogether { get; } = [];

        public List<ProjectSettings?> ReceivedSettings { get; } = [];
    }

    private sealed class FakeCodeVerifier(Func<SuggestionLocation, string?> check) : ISuggestionCodeVerifier
    {
        public List<SuggestionLocation> Checked { get; } = [];

        public IReadOnlyList<string?> Verify(SourceFile file, ProjectSettings? settings, IReadOnlyList<SuggestionLocation> suggestions)
        {
            Checked.AddRange(suggestions);
            return [.. suggestions.Select(check)];
        }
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

    private sealed class FakeRetriever(bool fail = false, bool related = false) : IKnowledgeRetriever
    {
        public List<KnowledgeSearchFilter?> Filters { get; } = [];

        public Task<SearchKnowledgeResult> SearchAsync(
            string query, int topK, RetrievalStrategy? strategy, KnowledgeSearchFilter? filter, CancellationToken cancellationToken)
        {
            // 診斷引用只在規則編號相同的規則頁內查詢；相關規範只在官方建議與風格文件內查詢（不含 Analyzer 規則頁）。
            var forDiagnostic = filter?.RuleIds?.Contains("CA2000") == true;
            if (forDiagnostic)
            {
                Filters.Add(filter);
            }

            if (fail)
            {
                throw new HttpRequestException("Ollama 未啟動");
            }

            var hit = new KnowledgeSearchHit(Guid.NewGuid(), Guid.NewGuid(), "CA2000", "Rule description", "...", Ca2000Url, "CA2000", 0.8, Kind: GuidelineKind.AnalyzerRule);
            var relatedHit = new KnowledgeSearchHit(Guid.NewGuid(), Guid.NewGuid(), "Coding conventions", "String data", "...", "https://learn.microsoft.com/x", null, 0.6);
            return Task.FromResult(new SearchKnowledgeResult("Vector", forDiagnostic ? [hit] : related ? [relatedHit] : []));
        }
    }
}
