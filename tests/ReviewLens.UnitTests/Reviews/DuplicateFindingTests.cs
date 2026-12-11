using ReviewLens.Application.Knowledge;
using ReviewLens.Application.Reviews;
using ReviewLens.Application.Reviews.CreateReview;
using ReviewLens.Domain.Reviews;
using DomainEvidence = ReviewLens.Domain.Reviews.EvidenceLevel;
using DomainSeverity = ReviewLens.Domain.Reviews.FindingSeverity;

namespace ReviewLens.UnitTests.Reviews;

/// <summary>同一個問題被不同的規範片段各回報一次時，合併為一項（情境取自評估結果中實際出現的重複）。</summary>
public sealed class DuplicateFindingTests
{
    private const string Code = "1\n2\n3\n4\n5\n6\n7\n8\n9\n10\n11\n12";

    private const string EfQuerying = "https://learn.microsoft.com/ef/core/performance/efficient-querying";
    private const string Naming = "https://learn.microsoft.com/dotnet/standard/design-guidelines/general-naming-conventions";
    private const string Parallel = "https://learn.microsoft.com/dotnet/standard/parallel-programming/potential-pitfalls-in-data-and-task-parallelism";

    [Fact]
    public void NPlusOne_ReportedByEagerAndLazyLoadingSections_IsMergedIntoOneFinding_WithBothCitations()
    {
        var result = Validate(
            [
                Hit("E1", EfQuerying, "Load related entities eagerly when possible"),
                Hit("E2", EfQuerying, "Beware of lazy loading"),
            ],
            new AdvisedFinding(8, 10, "Info", "Efficient Querying", "在迴圈中讀取關聯實體會導致額外的資料庫往返。", "使用 Include。", ["E1"],
                Identifier: "foreach (var blog in db.Blogs.ToList())"),
            new AdvisedFinding(8, 11, "Warning", "Efficient Querying", "在迴圈內存取 blog.Posts 會觸發延遲載入，導致 N+1 查詢。", null, ["E2"],
                Identifier: "foreach (var post in blog.Posts)"));

        var finding = Assert.Single(result.Findings);
        Assert.Equal("在迴圈內存取 blog.Posts 會觸發延遲載入，導致 N+1 查詢。", finding.Message);
        Assert.Equal(DomainSeverity.Warning, finding.Severity);
        Assert.Equal("使用 Include。", finding.Suggestion);
        Assert.Equal(new LineRange(8, 11), finding.Lines);
        Assert.Equal(2, finding.References.Count);
        Assert.Equal(DomainEvidence.GuidelineSupported, finding.Evidence);
        Assert.Equal(1, result.Rejections.MergedFindings);
        Assert.Equal(0, result.Rejections.RejectedFindings);
        Assert.Equal("DuplicateFinding", Assert.Single(result.RejectionDetails).Reason);
    }

    [Fact]
    public void DifferentParameters_OnTheSameLine_AreKeptSeparate()
    {
        var result = Validate(
            [Hit("E1", "https://learn.microsoft.com/dotnet/standard/design-guidelines/naming-parameters", "Naming Parameters")],
            new AdvisedFinding(3, 3, "Info", "Naming", "參數名稱 'qty' 不夠具描述性。", null, ["E1"], Identifier: "qty"),
            new AdvisedFinding(3, 3, "Info", "Naming", "參數名稱 'prc' 不夠具描述性。", null, ["E1"], Identifier: "prc"));

        Assert.Equal(2, result.Findings.Count);
        Assert.Equal(0, result.Rejections.MergedFindings);
    }

    [Fact]
    public void FindingThatNamesTwoParameters_DoesNotChainDifferentParametersTogether()
    {
        var result = Validate(
            [Hit("E1", Naming, "Using Abbreviations and Acronyms"), Hit("E2", "https://learn.microsoft.com/dotnet/csharp/fundamentals/coding-style/identifier-names", "Naming conventions")],
            new AdvisedFinding(3, 3, "Info", "Naming", "參數名稱 'amt' 使用了縮寫。", null, ["E1"]),
            new AdvisedFinding(3, 3, "Info", "Naming", "參數名稱 'curr' 使用了縮寫。", null, ["E1"]),
            new AdvisedFinding(3, 3, "Info", "Naming", "參數名稱 'amt' 和 'curr' 使用了縮寫。", null, ["E2"]),
            new AdvisedFinding(3, 3, "Info", "Naming", "參數名稱 'curr' 使用了縮寫，降低可讀性。", null, ["E2"]));

        Assert.Equal(["參數名稱 'amt' 使用了縮寫。", "參數名稱 'curr' 使用了縮寫。"], result.Findings.Select(f => f.Message));
        Assert.Equal(2, result.Rejections.MergedFindings);
    }

    [Fact]
    public void DifferentIssues_InTheSameDocument_WithDifferentLineRanges_AreKeptSeparate()
    {
        var result = Validate(
            [Hit("E1", Parallel, "Avoid Over-Parallelization"), Hit("E2", Parallel, "Avoid Writing to Shared Memory Locations")],
            new AdvisedFinding(6, 12, "Info", "Parallel", "內外層迴圈都使用 Parallel.For，屬於過度平行化。", null, ["E1"]),
            new AdvisedFinding(10, 10, "Warning", "Parallel", "在平行迴圈中直接寫入共享的 result 陣列。", null, ["E2"]));

        Assert.Equal(2, result.Findings.Count);
    }

    [Fact]
    public void SameAbbreviation_ReportedByTwoSections_IsMerged()
    {
        var result = Validate(
            [Hit("E1", Naming, "Using Abbreviations and Acronyms"), Hit("E2", Naming, "Word Choice")],
            new AdvisedFinding(3, 3, "Info", "Naming", "識別字名稱中使用了縮寫 'Ttl'。", null, ["E1"], Identifier: "CalcTtl"),
            new AdvisedFinding(3, 3, "Info", "Naming", "識別字名稱 'CalcTtl' 使用了縮寫，降低了可讀性。", null, ["E2"], Identifier: "CalcTtl"));

        Assert.Single(result.Findings);
        Assert.Equal(1, result.Rejections.MergedFindings);
    }

    [Fact]
    public void SameElement_CitedFromDifferentDocuments_IsMerged()
    {
        var result = Validate(
            [
                Hit("E1", "https://learn.microsoft.com/dotnet/standard/design-guidelines/names-of-classes-structs-and-interfaces", "Naming Enumerations"),
                Hit("E2", Naming, "Using Abbreviations and Acronyms"),
            ],
            new AdvisedFinding(1, 1, "Info", "Naming", "列舉型別名稱不應使用 'Enum' 後綴。", null, ["E1"], Identifier: "ShippingMethodEnum"),
            new AdvisedFinding(1, 1, "Info", "Naming", "識別字名稱中使用了縮寫 'Enum'。", null, ["E2"], Identifier: "ShippingMethodEnum"));

        Assert.Single(result.Findings);
    }

    [Fact]
    public void DifferentDocuments_WithoutAKnownCommonElement_AreKeptSeparate()
    {
        var result = Validate(
            [Hit("E1", "https://learn.microsoft.com/dotnet/csharp/asynchronous-programming/async-scenarios", "Yield"), Hit("E2", "https://learn.microsoft.com/dotnet/csharp/fundamentals/coding-style/coding-conventions", "Language guidelines")],
            new AdvisedFinding(5, 5, "Warning", "Async", "使用 Task.Result 會阻塞執行緒。", null, ["E1"]),
            new AdvisedFinding(5, 5, "Info", "Style", "這一行應使用字串插值。", null, ["E2"]));

        Assert.Equal(2, result.Findings.Count);
    }

    [Fact]
    public void GuidelineSupportedFinding_IsKeptAsPrimary_OverOneThatNeedsHumanReview()
    {
        var result = Validate(
            [Hit("E1", Naming, "Word Choice")],
            new AdvisedFinding(3, 3, "Warning", "Naming", "名稱 'CalcTtl' 不清楚。", null, [], Identifier: "CalcTtl"),
            new AdvisedFinding(3, 3, "Info", "Naming", "名稱 'CalcTtl' 使用了縮寫。", null, ["E1"], Identifier: "CalcTtl"));

        var finding = Assert.Single(result.Findings);
        Assert.Equal("名稱 'CalcTtl' 使用了縮寫。", finding.Message);
        Assert.Equal(DomainEvidence.GuidelineSupported, finding.Evidence);
    }

    [Fact]
    public void NPlusOne_ReportedOnNearbyLinesBySameSection_IsMergedWithTheLoopFinding()
    {
        // 實際的回應：同一段 lazy loading 規範分別點出第 8 行與第 11 行，eager loading 規範點出整個迴圈（第 9～13 行）。
        var result = Validate(
            [
                Hit("E1", EfQuerying, "Load related entities eagerly when possible"),
                Hit("E2", EfQuerying, "Beware of lazy loading"),
            ],
            new AdvisedFinding(9, 12, "Info", "Efficient Querying", "在迴圈內對每個客戶執行資料庫查詢會導致額外的資料庫往返。", "使用 Include。", ["E1"],
                Identifier: "foreach (var customer in customers)"),
            new AdvisedFinding(8, 8, "Info", "Efficient Querying", "此程式碼在迴圈內對每個客戶執行單獨的資料庫查詢，導致 N+1 問題。", null, ["E2"],
                Identifier: "var customers = await db.Customers.ToListAsync();"),
            new AdvisedFinding(11, 11, "Info", "Efficient Querying", "此陳述式在迴圈內為每個客戶產生額外的資料庫查詢。", null, ["E2"],
                Identifier: "await db.Orders.Where(o => o.CustomerId == customer.Id).ToListAsync()"));

        var finding = Assert.Single(result.Findings);
        Assert.Equal(new LineRange(8, 12), finding.Lines);
        Assert.Equal(2, finding.References.Count);
        Assert.Equal(2, result.Rejections.MergedFindings);
    }

    [Fact]
    public void SameSection_OnNearbyLines_WithDifferentIdentifiers_IsKeptSeparate()
    {
        var result = Validate(
            [Hit("E1", "https://learn.microsoft.com/dotnet/standard/design-guidelines/names-of-classes-structs-and-interfaces", "Naming Enumerations")],
            new AdvisedFinding(3, 3, "Info", "Naming", "列舉值名稱不應使用前綴。", null, ["E1"], Identifier: "ClrRed"),
            new AdvisedFinding(4, 4, "Info", "Naming", "列舉值名稱不應使用前綴。", null, ["E1"], Identifier: "ClrGreen"));

        Assert.Equal(2, result.Findings.Count);
    }

    [Fact]
    public void SameSection_OnNearbyLines_WithOneNameContainingTheOther_IsKeptSeparate()
    {
        var result = Validate(
            [Hit("E1", "https://learn.microsoft.com/dotnet/standard/design-guidelines/names-of-type-members", "Names of Properties")],
            new AdvisedFinding(3, 3, "Info", "Naming", "屬性名稱 'Expires' 是動詞。", null, ["E1"], Identifier: "Expires"),
            new AdvisedFinding(5, 5, "Info", "Naming", "屬性名稱 'ExpiresAt' 是動詞片語。", null, ["E1"], Identifier: "ExpiresAt"));

        Assert.Equal(2, result.Findings.Count);
    }

    [Fact]
    public void SameSection_FarApart_IsKeptSeparate()
    {
        var result = Validate(
            [Hit("E1", EfQuerying, "Beware of lazy loading")],
            new AdvisedFinding(2, 2, "Info", "Efficient Querying", "迴圈內觸發延遲載入。", null, ["E1"], Identifier: "order.Lines"),
            new AdvisedFinding(10, 10, "Info", "Efficient Querying", "迴圈內觸發延遲載入。", null, ["E1"], Identifier: "customer.Address"));

        Assert.Equal(2, result.Findings.Count);
    }

    [Theory]
    [InlineData(8, 8, 11, 11, 2)]
    [InlineData(3, 3, 4, 4, 0)]
    [InlineData(9, 13, 11, 11, -1)]
    public void LineGap_CountsLinesBetweenRanges(int s1, int e1, int s2, int e2, int expected) =>
        Assert.Equal(expected, ReviewAdviceValidator.LineGap(new LineRange(s1, e1), new LineRange(s2, e2)));

    [Theory]
    [InlineData(8, 10, 8, 11, 0.75)]
    [InlineData(6, 12, 10, 10, 1.0 / 7)]
    [InlineData(1, 2, 3, 4, 0)]
    public void LineSimilarity_IsOverlapDividedByUnion(int s1, int e1, int s2, int e2, double expected) =>
        Assert.Equal(expected, ReviewAdviceValidator.LineSimilarity(new LineRange(s1, e1), new LineRange(s2, e2)), 3);

    [Theory]
    [InlineData("qty", "prc", false)]
    [InlineData("CalcTtl", "Ttl", true)]
    [InlineData("x", "index", false)]
    [InlineData("foreach(varpostinblog.Posts)", "foreach(varbloginblogs)", null)]
    [InlineData("foreach(varpostinblog.Posts)", "blog.Posts", true)]
    public void SameSubject_ComparesNamedElements(string a, string b, bool? expected) =>
        Assert.Equal(expected, ReviewAdviceValidator.SameSubject([a], [b]));

    [Fact]
    public void SameSubject_IsUnknown_WhenEitherSideNamesNothing() =>
        Assert.Null(ReviewAdviceValidator.SameSubject([], ["qty"]));

    private static LabeledEvidence Hit(string label, string url, string heading) =>
        new(label, new KnowledgeSearchHit(Guid.NewGuid(), Guid.NewGuid(), "Doc", heading, "content", url, null, 0.8));

    private static ValidatedAdvice Validate(IReadOnlyList<LabeledEvidence> evidence, params AdvisedFinding[] findings)
    {
        var request = new ReviewAdviceRequest("A.cs", Code, [], evidence);
        var scores = findings.Select((f, i) => (f, i))
            .SelectMany(x => x.f.EvidenceLabels.Select(l => (x.i, l)))
            .ToDictionary(x => (x.i, x.l), _ => 0.9);
        return ReviewAdviceValidator.Validate(new ReviewAdvice([], findings), request, [], scores);
    }
}
