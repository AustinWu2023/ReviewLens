using ReviewLens.Application.Knowledge;
using ReviewLens.Application.Reviews;
using ReviewLens.Application.Reviews.CreateReview;
using ReviewLens.Domain.Knowledge;
using ReviewLens.Domain.Reviews;
using DomainEvidence = ReviewLens.Domain.Reviews.EvidenceLevel;
using DomainSeverity = ReviewLens.Domain.Reviews.FindingSeverity;

namespace ReviewLens.UnitTests.Reviews;

/// <summary>LLM 回應的驗證規則（計畫書 9 步驟 8～9）。</summary>
public sealed class ReviewAdviceValidatorTests
{
    private const string Code = "line1\nline2\nline3\nline4\nline5\nline6";

    private static readonly KnowledgeSearchHit Hit = new(Guid.NewGuid(), Guid.NewGuid(), "Async", "Avoid async void", "...", "https://learn.microsoft.com/a", null, 0.8);

    private static readonly ReviewAdviceRequest Request = new(
        "A.cs",
        Code,
        [new LabeledDiagnostic("D1", new CodeDiagnostic("RL0001", "t", "Method 'Save' is async void", DomainSeverity.Warning, 2, 2, "Async", []))],
        [new LabeledEvidence("E1", Hit)]);

    private static readonly ReviewFinding Roslyn = new(
        new LineRange(2, 2), DomainSeverity.Warning, "Async", "Method 'Save' is async void", null, "RL0001", DomainEvidence.RoslynConfirmed, []);

    [Fact]
    public void RelevantCitation_IsGuidelineSupported()
    {
        var result = Validate([Finding(5, ["E1"])], score: 0.6);

        var finding = Assert.Single(result.Findings);
        Assert.Equal(DomainEvidence.GuidelineSupported, finding.Evidence);
        Assert.Equal(Hit.SourceUrl, Assert.Single(finding.References).Url);
        Assert.Null(finding.DiagnosticId);
    }

    [Fact]
    public void IrrelevantCitation_IsDropped_AndFindingNeedsHumanReview()
    {
        var result = Validate([Finding(5, ["E1"])], score: 0.3);

        var finding = Assert.Single(result.Findings);
        Assert.Equal(DomainEvidence.NeedsHumanReview, finding.Evidence);
        Assert.Empty(finding.References);
        Assert.Equal(1, result.Rejections.IrrelevantEvidence);
    }

    [Fact]
    public void NonexistentEvidenceLabel_IsCountedAsInvalid()
    {
        var result = Validate([Finding(5, ["E9", "D1"])], score: 0.9);

        Assert.Equal(DomainEvidence.NeedsHumanReview, Assert.Single(result.Findings).Evidence);
        Assert.Equal(2, result.Rejections.InvalidEvidence);
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(3, 2)]
    [InlineData(6, 7)]
    public void OutOfRangeLines_AreDropped(int start, int end)
    {
        var result = Validate([Finding(start, [], end)], score: 0);

        Assert.Empty(result.Findings);
        Assert.Equal(1, result.Rejections.InvalidLines);
    }

    [Fact]
    public void FindingsOverlappingRoslyn_OrRepeatingItsMessage_AreDuplicates()
    {
        var result = Validate(
            [Finding(2, []), Finding(5, [], message: "Method 'Save' is async void"), Finding(6, [])],
            score: 0);

        Assert.Equal(6, Assert.Single(result.Findings).Lines.Start);
        Assert.Equal(2, result.Rejections.Duplicates);
    }

    [Fact]
    public void NamingCasingFindings_AreRejected_OtherNamingFindingsAreKept()
    {
        var result = Validate(
            [
                Finding(3, [], message: "參數名稱應使用駝式命名法 (camelCase)。"),
                Finding(4, [], message: "Class name should be in PascalCase"),
                Finding(5, [], message: "方法名稱應該是動詞，例如 GetDescription。"),
                Finding(6, [], message: "類別名稱不應加上前綴 C。"),
            ],
            score: 0);

        Assert.Equal([5, 6], result.Findings.Select(f => f.Lines.Start).ToList());
        Assert.Equal(2, result.Rejections.NamingCasing);
        Assert.Equal(2, result.Rejections.RejectedFindings);
    }

    [Fact]
    public void Quote_MustAppearInCitedExcerpt()
    {
        var hit = Hit with { Content = "- Use [string interpolation](../tokens.md) to concatenate short strings, as shown in the following code." };
        var request = Request with { Evidence = [new LabeledEvidence("E1", hit)] };
        AdvisedFinding Quoted(int line, string quote) => new(line, line, "Info", "Style", $"訊息 {line}", "建議", ["E1"], quote);

        var result = ReviewAdviceValidator.Validate(
            new ReviewAdvice([], [Quoted(4, "Use string interpolation to concatenate short strings."), Quoted(5, "Avoid catching general exceptions in samples."), Quoted(6, "")]),
            request, [Roslyn], new Dictionary<(int, string), double>());

        Assert.Equal(4, Assert.Single(result.Findings).Lines.Start);
        Assert.Equal(2, result.Rejections.InvalidQuotes);
    }

    [Theory]
    [InlineData("Use string interpolation to concatenate short strings", true)]
    [InlineData("use STRING interpolation, to concatenate short strings!", true)]
    [InlineData("Use string interpolation", false)]
    [InlineData("Prefer raw string literals to escape sequences", false)]
    public void QuoteAppearsIn_ToleratesMarkdownAndPunctuation(string quote, bool expected) =>
        Assert.Equal(expected, ReviewAdviceValidator.QuoteAppearsIn(quote, "- Use [string interpolation](../x.md) to concatenate short strings."));

    [Theory]
    [InlineData("Error", DomainSeverity.Warning)]
    [InlineData("warning", DomainSeverity.Warning)]
    [InlineData("Info", DomainSeverity.Info)]
    [InlineData("Critical", DomainSeverity.Info)]
    public void AiSeverity_IsCappedAtWarning(string severity, DomainSeverity expected) =>
        Assert.Equal(expected, ReviewAdviceValidator.ToSeverity(severity));

    [Fact]
    public void Suggestions_OnlyForKnownDiagnostics_AndTextIsTrimmed()
    {
        var advice = new ReviewAdvice([new DiagnosticSuggestion("D1", " 改回傳 Task "), new DiagnosticSuggestion("D7", "不存在"), new DiagnosticSuggestion("D1", "第二次")],
            []);

        var result = ReviewAdviceValidator.Validate(advice, Request, [Roslyn], new Dictionary<(int, string), double>());

        Assert.Equal("改回傳 Task", Assert.Single(result.SuggestionsByDiagnosticLabel).Value);
    }

    [Fact]
    public void AtMostTenFindings_AndLongTextIsTruncated()
    {
        var longMessage = new string('x', 5000);
        var advice = new ReviewAdvice([], Enumerable.Range(0, 15).Select(_ => Finding(5, [], message: longMessage)).ToList());

        var result = ReviewAdviceValidator.Validate(advice, Request, [], new Dictionary<(int, string), double>());

        Assert.Equal(ReviewAdviceValidator.MaxFindings, result.Findings.Count);
        Assert.All(result.Findings, f => Assert.Equal(ReviewAdviceValidator.MaxMessageLength, f.Message.Length));
    }

    private static ValidatedAdvice Validate(IReadOnlyList<AdvisedFinding> findings, double score)
    {
        var scores = findings.Select((f, i) => (f, i))
            .SelectMany(x => x.f.EvidenceLabels.Select(l => (x.i, l)))
            .Where(x => x.l == "E1")
            .ToDictionary(x => (x.i, x.l), _ => score);
        return ReviewAdviceValidator.Validate(new ReviewAdvice([], findings), Request, [Roslyn], scores);
    }

    private static AdvisedFinding Finding(int start, IReadOnlyList<string> evidence, int? end = null, string message = "訊息") =>
        new(start, end ?? start, "Warning", "Design", message, "建議", evidence);
}

public sealed class CitationVerifierTests
{
    [Fact]
    public async Task ScoresEachCitedLabel_WithCosineSimilarity()
    {
        var hit = new KnowledgeSearchHit(Guid.NewGuid(), Guid.NewGuid(), "Async", null, "async void", "https://x", null, 1);
        var advice = new ReviewAdvice([], [new AdvisedFinding(1, 1, "Info", "c", "async void", null, ["E1", "E9"])]);

        var scores = await new CitationVerifier(new KeywordEmbedder()).ScoreAsync(advice, [new LabeledEvidence("E1", hit)], CancellationToken.None);

        Assert.True(Assert.Single(scores).Value > 0.9); // E9 不存在，不計分
    }

    [Fact]
    public async Task WithoutEmbedder_NoCitationCanBeVerified()
    {
        var hit = new KnowledgeSearchHit(Guid.NewGuid(), Guid.NewGuid(), "Async", null, "async void", "https://x", null, 1);
        var advice = new ReviewAdvice([], [new AdvisedFinding(1, 1, "Info", "c", "async void", null, ["E1"])]);

        Assert.Empty(await new CitationVerifier().ScoreAsync(advice, [new LabeledEvidence("E1", hit)], CancellationToken.None));
    }

    [Fact]
    public void CosineSimilarity_Basics()
    {
        Assert.Equal(1, CitationVerifier.CosineSimilarity([1, 0], [2, 0]), 6);
        Assert.Equal(0, CitationVerifier.CosineSimilarity([1, 0], [0, 1]), 6);
        Assert.Equal(0, CitationVerifier.CosineSimilarity([0, 0], [0, 1]), 6);
    }

    /// <summary>含有 async 的文字 → [1, 0]，其他 → [0, 1]。</summary>
    private sealed class KeywordEmbedder : ITextEmbedder
    {
        public int Dimensions => 2;

        public string ModelName => "keyword";

        public Task<IReadOnlyList<ReadOnlyMemory<float>>> EmbedAsync(IReadOnlyList<string> texts, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<ReadOnlyMemory<float>>>(
                texts.Select(t => new ReadOnlyMemory<float>(t.Contains("async") ? [1f, 0f] : [0f, 1f])).ToList());
    }
}
