using ReviewLens.Application.Reviews;
using FindingSeverity = ReviewLens.Domain.Reviews.FindingSeverity;
using ReviewLens.Infrastructure.Reviews.Analysis;

namespace ReviewLens.UnitTests.Reviews;

/// <summary>以真正的 Roslyn 與官方 NetAnalyzers 分析程式碼片段（分析器 DLL 由建置複製到輸出目錄的 Analyzers/）。</summary>
public sealed class RoslynCodeAnalyzerTests
{
    private static readonly RoslynCodeAnalyzer Analyzer = new();

    [Fact]
    public void LoadsOfficialNetAnalyzers()
    {
        Assert.True(Analyzer.AnalyzerCount > 100, $"只載入 {Analyzer.AnalyzerCount} 個分析器");
    }

    [Fact]
    public async Task AsyncVoid_IsReported_ButEventHandlerIsNot()
    {
        var result = await AnalyzeAsync("""
            public class Page
            {
                public async void Save() { await Task.Delay(1); }
                public async void OnClick(object sender, EventArgs e) { await Task.Delay(1); }
                public async void OnLoaded(object sender, RoutedEventArgs e) { await Task.Delay(1); }
            }
            """);

        var finding = Assert.Single(result.Diagnostics, d => d.Id == "RL0001");
        Assert.Equal(3, finding.StartLine);
        Assert.Equal(FindingSeverity.Warning, finding.Severity);
        Assert.Contains("docs/csharp/asynchronous-programming/async-scenarios.md", finding.GuidelinePaths);
    }

    [Fact]
    public async Task NamingRules_FollowDesignGuidelines()
    {
        var result = await AnalyzeAsync("""
            public interface repository { void Save(int Id, int _); }
            public class order_service : repository
            {
                public void Save(int id, int _) { }
                public string name { get; set; }
                public override string ToString() => name;
                void repository_helper() { }
            }
            """);

        Assert.Equal(
            ["RL1001", "RL1002", "RL1003", "RL1003", "RL1004"],
            result.Diagnostics.Select(d => d.Id).Order().ToList());
        Assert.Contains(result.Diagnostics, d => d.Id == "RL1001" && d.Message.Contains("'IRepository'"));
        Assert.Contains(result.Diagnostics, d => d.Id == "RL1004" && d.Message.Contains("'Id'"));
    }

    [Fact]
    public async Task OfficialCaRules_AreReported_WithCategory()
    {
        var result = await AnalyzeAsync("""
            public class Loader
            {
                public async Task<string> LoadAsync()
                {
                    var reader = new StreamReader("data.txt");
                    await Task.Delay(1);
                    return File.ReadAllText("data.txt");
                }
            }
            """);

        Assert.Contains(result.Diagnostics, d => d is { Id: "CA2000", Category: "Reliability", StartLine: 5 });
        Assert.Contains(result.Diagnostics, d => d is { Id: "CA1849", StartLine: 7 });
        Assert.Contains(result.Diagnostics, d => d is { Id: "CA2007", Severity: FindingSeverity.Info });
    }

    [Fact]
    public async Task SyntaxErrors_AreReportedWithLineNumbers()
    {
        var result = await AnalyzeAsync("public class A\n{\n    int x = 1\n}\n");

        var error = Assert.Single(result.Diagnostics, d => d.Id == "CS1002");
        Assert.Equal(FindingSeverity.Error, error.Severity);
        Assert.Equal("Compiler", error.Category);
        Assert.Equal(3, error.StartLine);
    }

    [Fact]
    public async Task MissingReferences_AreSkippedAndCounted()
    {
        var result = await AnalyzeAsync("""
            using MyCompany.Orders;
            public class OrderController
            {
                private readonly IOrderRepository _repository;
                public OrderController(IOrderRepository repository) => _repository = repository;
            }
            """);

        Assert.DoesNotContain(result.Diagnostics, d => d.Id is "CS0246" or "CS0234");
        Assert.True(result.SkippedDiagnostics > 0);
    }

    [Fact]
    public async Task CleanCode_HasNoDiagnostics()
    {
        var result = await AnalyzeAsync("""
            namespace Shop;

            public sealed class PriceCalculator
            {
                public decimal Total(IEnumerable<decimal> prices) => prices.Sum();
            }
            """);

        Assert.Empty(result.Diagnostics);
        Assert.Equal(0, result.SkippedDiagnostics);
    }

    [Theory]
    [InlineData("Customer", true)]
    [InlineData("customer", false)]
    [InlineData("Order_Item", false)]
    public void IsPascalCase(string name, bool expected) => Assert.Equal(expected, NamingAnalyzer.IsPascalCase(name));

    private static Task<CodeAnalysisResult> AnalyzeAsync(string code) =>
        Analyzer.AnalyzeAsync("Sample.cs", code, CancellationToken.None);
}
