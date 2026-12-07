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
    public async Task Declarations_ListTypesEnumsAndMethodsWithTheirLines()
    {
        var result = await AnalyzeAsync("""
            [Flags]
            public enum Permissions { None = 0, Read = 1 }
            public enum Color { Red }
            public sealed class Store<T>
            {
                public Task SaveAsync() => Task.CompletedTask;
            }
            """);

        Assert.Equal(
            [
                new CodeDeclaration("Permissions", DeclarationKind.Enum, 2, IsFlagsEnum: true),
                new CodeDeclaration("Color", DeclarationKind.Enum, 3),
                new CodeDeclaration("Store", DeclarationKind.Type, 4),
                new CodeDeclaration("SaveAsync", DeclarationKind.Method, 6),
            ],
            result.Declarations);
    }

    [Fact]
    public async Task Declarations_MarkControllerActions()
    {
        var result = await AnalyzeAsync("""
            using Microsoft.AspNetCore.Mvc;

            public sealed class OrdersController : Controller
            {
                public IActionResult Details(int id) => View();
                [NonAction] public IActionResult Render() => View();
                private IActionResult Helper() => View();
                public static string Version() => "1";
            }

            public sealed class OrderService
            {
                public string Details() => "";
            }
            """);

        Assert.Equal(
            ["Details"],
            result.Declarations.Where(d => d.Kind == DeclarationKind.Method && d.IsControllerAction).Select(d => d.Name));
    }

    [Fact]
    public async Task Declarations_MarkControllersAndActionsThatRequireAuthorization()
    {
        var result = await AnalyzeAsync("""
            using Microsoft.AspNetCore.Authorization;
            using Microsoft.AspNetCore.Mvc;

            [Authorize]
            public sealed class AccountController : Controller
            {
                [AllowAnonymous]
                public IActionResult Login() => View();

                public IActionResult Logout() => RedirectToAction(nameof(Login));
            }

            public sealed class ReportsController : Controller
            {
                [Authorize]
                public IActionResult Export() => View();

                public IActionResult Index() => View();
            }

            [AllowAnonymous]
            [Authorize]
            public sealed class PublicController : Controller
            {
                public IActionResult Index() => View();
            }
            """);

        Assert.Equal(
            ["AccountController", "Logout", "Export"],
            result.Declarations.Where(d => d.RequiresAuthorization).Select(d => d.Name));
    }

    [Fact]
    public async Task Declarations_ListEachBaseTypeOfAType()
    {
        var result = await AnalyzeAsync("""
            public sealed class EncryptedData : System.IO.MemoryStream, IEnumerable<byte>
            {
                IEnumerator<byte> IEnumerable<byte>.GetEnumerator() => throw new NotSupportedException();
                System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => throw new NotSupportedException();
            }
            """);

        Assert.Equal(
            [
                new CodeDeclaration("EncryptedData", DeclarationKind.Type, 1, TypeName: "MemoryStream"),
                new CodeDeclaration("EncryptedData", DeclarationKind.Type, 1, TypeName: "IEnumerable"),
            ],
            result.Declarations.Where(d => d.Kind == DeclarationKind.Type));
    }

    [Fact]
    public async Task Declarations_MarkInterfacesSeparatelyFromTypes()
    {
        var result = await AnalyzeAsync("""
            public interface IConverter<TSource, TTarget> : IDisposable
            {
            }
            public struct Point { }
            """);

        Assert.Equal(
            [
                new CodeDeclaration("IConverter", DeclarationKind.Interface, 1, TypeName: "IDisposable"),
                new CodeDeclaration("Point", DeclarationKind.Type, 4),
            ],
            result.Declarations);
    }

    [Fact]
    public async Task Declarations_ListEventsParametersAndPropertiesWithTheirLines()
    {
        var result = await AnalyzeAsync("""
            public sealed class Download
            {
                public event EventHandler? Completed, Failed;
                public bool Contains(int value, byte[] buffer, System.Collections.Generic.List<string>? names) => value > 0;
                public bool? CanResize { get; set; }
            }
            """);

        Assert.Equal(
            [
                new CodeDeclaration("Download", DeclarationKind.Type, 1),
                new CodeDeclaration("Completed", DeclarationKind.Event, 3),
                new CodeDeclaration("Failed", DeclarationKind.Event, 3),
                new CodeDeclaration("Contains", DeclarationKind.Method, 4),
                new CodeDeclaration("value", DeclarationKind.Parameter, 4, TypeName: "int"),
                new CodeDeclaration("buffer", DeclarationKind.Parameter, 4, TypeName: "byte"),
                new CodeDeclaration("names", DeclarationKind.Parameter, 4, TypeName: "List"),
                new CodeDeclaration("CanResize", DeclarationKind.Property, 5, TypeName: "bool"),
            ],
            result.Declarations);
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

    private const string OrderServiceCode = """
        namespace Shop;

        public sealed class OrderService(IOrderRepository repository)
        {
            public int PendingCount()
            {
                int count = repository.CountPending();
                return count;
            }
        }
        """;

    private const string OrderRepositoryCode = """
        namespace Shop;

        public interface IOrderRepository
        {
            string CountPending();
        }
        """;

    [Fact]
    public async Task FilesAnalyzedTogether_ResolveEachOthersTypes_AndReportErrorsSingleFileAnalysisSkips()
    {
        // 單檔分析看不到 IOrderRepository：回傳 string 卻指定給 int 的錯誤無法判斷，只能當成缺少參考而略過。
        var alone = await Analyzer.AnalyzeAsync("OrderService.cs", OrderServiceCode, CancellationToken.None);
        Assert.DoesNotContain(alone.Diagnostics, d => d.Id == "CS0029");
        Assert.True(alone.SkippedDiagnostics > 0);

        var together = await Analyzer.AnalyzeAsync(
            [new SourceFile("OrderService.cs", OrderServiceCode), new SourceFile("IOrderRepository.cs", OrderRepositoryCode)],
            settings: null, CancellationToken.None);

        Assert.Equal(2, together.Count);
        var error = Assert.Single(together[0].Diagnostics);
        Assert.Equal(("CS0029", 7), (error.Id, error.StartLine));
        Assert.Equal(0, together[0].SkippedDiagnostics);
        Assert.Empty(together[1].Diagnostics);
    }

    [Fact]
    public async Task PartialClassAcrossFiles_IsResolved()
    {
        var results = await Analyzer.AnalyzeAsync(
            [
                new SourceFile("Order.cs", "namespace Shop;\n\npublic sealed partial class Order\n{\n    public decimal Total => Price * Quantity;\n}"),
                new SourceFile("Order.Fields.cs", "namespace Shop;\n\npublic sealed partial class Order\n{\n    public decimal Price { get; init; }\n\n    public int Quantity { get; init; }\n}"),
            ],
            settings: null, CancellationToken.None);

        Assert.All(results, result => Assert.Empty(result.Diagnostics));
        Assert.All(results, result => Assert.Equal(0, result.SkippedDiagnostics));
    }

    [Fact]
    public async Task FilesAnalyzedTogether_EachDiagnosticAndDeclarationBelongsToItsOwnFile()
    {
        var results = await Analyzer.AnalyzeAsync(
            [
                new SourceFile("A.cs", "public sealed class A\n{\n}"),
                new SourceFile("B.cs", "public sealed class B\n{\n    public async void Save() => await Task.Delay(1);\n}"),
            ],
            settings: null, CancellationToken.None);

        Assert.DoesNotContain(results[0].Diagnostics, d => d.Id == "RL0001");
        Assert.Contains(results[1].Diagnostics, d => d.Id == "RL0001" && d.StartLine == 3);
        Assert.Equal(["A"], results[0].Declarations.Where(d => d.Kind == DeclarationKind.Type).Select(d => d.Name));
        Assert.Equal(["B"], results[1].Declarations.Where(d => d.Kind == DeclarationKind.Type).Select(d => d.Name));
    }

    [Fact]
    public async Task SourceGeneratedPartialMembers_AreSkipped_ButOtherMissingImplementationsAreReported()
    {
        var result = await AnalyzeAsync("""
            using System.Text.RegularExpressions;

            public static partial class Patterns
            {
                [GeneratedRegex("^[a-z]+$")]
                private static partial Regex Word();

                [System.Text.RegularExpressions.GeneratedRegexAttribute("^[0-9]+$")]
                private static partial Regex Digits { get; }

                private static partial int Missing();

                public static bool IsWord(string text) => Word().IsMatch(text) && !Digits.IsMatch(text) && Missing() > 0;
            }
            """);

        var error = Assert.Single(result.Diagnostics);
        Assert.Equal(("CS8795", 11), (error.Id, error.StartLine));
        Assert.Equal(2, result.SkippedDiagnostics);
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

    [Fact]
    public async Task FieldNaming_PublicFieldsUsePascalCase_PrivateFieldsFollowConventions()
    {
        var result = await AnalyzeAsync("""
            public class Settings
            {
                public const int maxRetries = 3;
                public static int defaultTimeout = 30;
                protected string connection_name = "";
                public const int MaxItems = 10;
                public static readonly string Version = "1";

                private int Count;
                private static int instanceCount;
                [ThreadStatic] private static int s_depth;
                private const int retryDelay = 100;
                private int _total;
                private static int s_created;
                [ThreadStatic] private static int t_current;
                private const int DefaultDelay = 50;
                private int _;

                public int Sum() => Count + instanceCount + s_depth + retryDelay + _total + s_created + t_current + DefaultDelay + _;
            }

            public enum Color { red, Green }
            """);

        var fields = result.Diagnostics.Where(d => d.Id is "RL1005" or "RL1006").ToList();
        Assert.Equal(
            ["RL1005:3", "RL1005:4", "RL1005:5", "RL1006:9", "RL1006:10", "RL1006:11", "RL1006:12"],
            fields.Select(d => $"{d.Id}:{d.StartLine}").ToList());
        Assert.All(fields.Where(d => d.Id == "RL1005"), d => Assert.Equal(FindingSeverity.Warning, d.Severity));
        Assert.All(fields.Where(d => d.Id == "RL1006"), d => Assert.Equal(FindingSeverity.Info, d.Severity));
        Assert.Contains(fields, d => d.StartLine == 9 && d.Message.Contains("Private field 'Count' should use _camelCase"));
        Assert.Contains(fields, d => d.StartLine == 10 && d.Message.Contains("s_camelCase"));
        Assert.Contains(fields, d => d.StartLine == 11 && d.Message.Contains("t_camelCase"));
        Assert.Contains(fields, d => d.StartLine == 12 && d.Message.Contains("constant 'retryDelay' should use PascalCase"));
        Assert.Contains("docs/standard/design-guidelines/names-of-type-members.md", fields[0].GuidelinePaths);
        Assert.Contains("docs/csharp/fundamentals/coding-style/identifier-names.md", fields[^1].GuidelinePaths);
    }

    [Fact]
    public async Task PropertiesMatchingGetMethods_AreReported()
    {
        var result = await AnalyzeAsync("""
            public class Basket
            {
                private readonly List<string> _items = [];
                public int Count => _items.Count;
                public int GetCount() => _items.Count;
                public string TextWriter { get; set; } = "";
                public string GetTextWriter(int value) => TextWriter;
                public int Total => 0;
                public int GetTotalPrice() => 0;
                public string this[int index] => _items[index];
                public string GetItem(int index) => _items[index];
                public virtual int Size => 0;
            }

            public sealed class Box : Basket
            {
                public override int Size => 1;
                public int GetSize() => Size;
            }
            """);

        var pairs = result.Diagnostics.Where(d => d.Id == "RL1007").ToList();
        Assert.Equal(["RL1007:4", "RL1007:6"], pairs.Select(d => $"{d.Id}:{d.StartLine}").ToList());
        Assert.Contains("Property 'Count' matches the name of the method 'GetCount'", pairs[0].Message);
        Assert.Equal(FindingSeverity.Warning, pairs[0].Severity);
        Assert.Contains("'GetCount'", pairs[0].Suggestion);
        Assert.Contains("docs/standard/design-guidelines/names-of-type-members.md", pairs[0].GuidelinePaths);
    }

    [Fact]
    public async Task HungarianNotation_IsReported_OnlyWhenThePrefixMatchesTheType()
    {
        var result = await AnalyzeAsync("""
            public class Shipment
            {
                private string _strCarrier = "";
                private static int s_iCount;
                public decimal Cost(int iWeight, bool bExpress, string iPhone, bool isFast, int index) => iWeight;
                public void Run(List<int> lstItems, int[] arrSizes, DateTime? dtStart, object oTag)
                {
                    decimal dRate = 0.95m;
                    string sMessage = "x", strName = "y";
                    foreach (int nValue in lstItems) { }
                    if (oTag is char chCode) { }
                    int.TryParse("1", out int iParsed);
                    Func<int, int> f = iInput => iInput;
                    string name = "", sId = "", text = "";
                    object strOwner = "";
                }
            }

            public abstract class Base { public abstract void Save(int iCount); }
            public sealed class Derived : Base { public override void Save(int iCount) { } }
            public static class Native
            {
                [System.Runtime.InteropServices.DllImport("user32.dll")]
                public static extern int GetWindowText(System.IntPtr hWnd, System.Text.StringBuilder lpString, int nMaxCount);
            }
            """);

        var hungarian = result.Diagnostics.Where(d => d.Id == "RL1008").ToList();
        Assert.Equal(
            ["3 _strCarrier", "4 s_iCount", "5 iWeight", "5 bExpress", "6 lstItems", "6 arrSizes", "6 dtStart", "6 oTag",
             "8 dRate", "9 sMessage", "9 strName", "10 nValue", "11 chCode", "12 iParsed", "13 iInput", "14 sId", "19 iCount"],
            hungarian.Select(d => $"{d.StartLine} {d.Message.Split('\'')[1]}").ToList());
        Assert.Equal("'iWeight' uses Hungarian notation; the prefix 'i' only repeats the type 'int'", hungarian[2].Message);
        Assert.Equal(FindingSeverity.Warning, hungarian[2].Severity);
        Assert.Contains("'weight'", hungarian[2].Suggestion);
        Assert.Contains("'_carrier'", hungarian[0].Suggestion);
        Assert.Contains("docs/standard/design-guidelines/general-naming-conventions.md", hungarian[0].GuidelinePaths);
    }

    [Fact]
    public async Task DynamicSqlCommands_AreReportedByCA2100_WithoutStringInterpolationAdvice()
    {
        var result = await AnalyzeAsync("""
            using System.Data.Common;

            public sealed class UserRepository
            {
                public object? ByName(DbConnection connection, string name)
                {
                    using DbCommand command = connection.CreateCommand();
                    command.CommandText = "SELECT * FROM Users WHERE Name = '" + name + "'";
                    return command.ExecuteScalar();
                }

                public object? ById(DbConnection connection, string id)
                {
                    using DbCommand command = connection.CreateCommand();
                    command.CommandText = $"DELETE FROM Orders WHERE Id = '{id}'";
                    return command.ExecuteScalar();
                }

                public object? Safe(DbConnection connection, string name)
                {
                    using DbCommand command = connection.CreateCommand();
                    command.CommandText = "SELECT * FROM Users WHERE Name = @name";
                    DbParameter parameter = command.CreateParameter();
                    parameter.ParameterName = "@name";
                    parameter.Value = name;
                    command.Parameters.Add(parameter);
                    return command.ExecuteScalar();
                }

                public string Greet(string name) => "Hello, " + name;
            }
            """);

        Assert.Equal(["CA2100:8", "CA2100:15"], result.Diagnostics.Where(d => d.Id == "CA2100").Select(d => $"{d.Id}:{d.StartLine}").ToList());
        Assert.All(result.Diagnostics.Where(d => d.Id == "CA2100"), d => Assert.Equal(FindingSeverity.Warning, d.Severity));

        // SQL 串接改成插值一樣有 SQL Injection 的風險，因此 RL2007 只回報一般字串的串接。
        Assert.Equal([30], result.Diagnostics.Where(d => d.Id == "RL2007").Select(d => d.StartLine).ToList());
    }

    [Fact]
    public async Task TopLevelStatements_AreCompiledAsAnExecutable_WithoutNamingTheSynthesizedMain()
    {
        var result = await AnalyzeAsync("""
            var builder = WebApplication.CreateBuilder(args);
            var app = builder.Build();
            app.Run();
            """);

        Assert.DoesNotContain(result.Diagnostics, d => d.Id is "CS8805" or "RL1003");
    }

    [Fact]
    public async Task CompilerErrorsCausedByTypesInOtherFiles_AreSkipped_ButOtherErrorsAreReported()
    {
        var result = await AnalyzeAsync("""
            public sealed class Device : BaseEntity
            {
                public Guid Key => Id;

                public bool SameAs(Device? other) => other != null && other.Id == Id;

                public void Configure(EntityTypeBuilder<Device> builder) =>
                    builder.Property(x => x.Key).HasConversion(v => v.ToString(), v => Guid.Parse(v));

                public int Broken() => "text";
            }
            """);

        // 只剩與其他檔案無關的錯誤（string 不能轉成 int）；BaseEntity、EntityTypeBuilder 連帶的錯誤都略過並計數。
        Assert.Equal(["CS0029:10"], result.Diagnostics.Where(d => d.Id.StartsWith("CS", StringComparison.Ordinal)).Select(d => $"{d.Id}:{d.StartLine}").ToList());
        Assert.True(result.SkippedDiagnostics > 0);
    }

    [Fact]
    public async Task OverloadErrorsCausedByAnotherArgumentOfAnUnresolvedType_AreSkipped()
    {
        var result = await AnalyzeAsync("""
            using System.Security.Claims;

            public sealed class PrincipalFactory
            {
                public ClaimsPrincipal Create(TestHost host)
                {
                    var claim = new Claim(ClaimNames.Subject, "subject");
                    var address = new Uri(host.BaseAddress, "ws");
                    return new ClaimsPrincipal(new ClaimsIdentity([claim], address.ToString()));
                }

                public Uri Broken() => new Uri("http://localhost", 42);
            }
            """);

        // ClaimNames、TestHost 定義在其他檔案：編譯器改選其他多載，第二個引數因此「無法轉換」；
        // 這是連帶錯誤，略過。與其他檔案無關的錯誤（int 不能轉成 bool／UriKind）照常回報。
        Assert.Equal(["CS1503:12"], result.Diagnostics.Where(d => d.Id.StartsWith("CS", StringComparison.Ordinal)).Select(d => $"{d.Id}:{d.StartLine}").ToList());
    }

    [Fact]
    public async Task UnassignedLocalErrors_CausedByAnUnresolvedTypeInTheCondition_AreSkipped()
    {
        var result = await AnalyzeAsync("""
            public sealed class ShipmentPlanner
            {
                private OrderDraft? _draft;

                public void Load(OrderDraft draft) => _draft = draft;

                public void SetWeight(double weight)
                {
                    if (_draft.Options.TryGetValue("Shipping", out object? value) &&
                        value is Dictionary<string, object?> shipping)
                    {
                        shipping["Weight"] = weight;
                    }
                }
            }
            """);

        Assert.DoesNotContain(result.Diagnostics, d => d.Id.StartsWith("CS", StringComparison.Ordinal));
    }

    [Fact]
    public async Task InaccessibleFrameworkTypes_WithTheSameNameAsATypeInAnotherFile_AreSkipped()
    {
        var result = await AnalyzeAsync("""
            public sealed class TokenClassifier
            {
                public string RefreshLabel { get; } = nameof(TokenType.Refresh);

                public bool IsRefresh(string label) => label == RefreshLabel;
            }
            """);

        Assert.DoesNotContain(result.Diagnostics, d => d.Id.StartsWith("CS", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ConfigureAwait_IsNotReportedInTestClasses()
    {
        var result = await AnalyzeAsync("""
            public sealed class OrderTests
            {
                [Fact]
                public async Task Loads() => await Task.Delay(1);

                private static async Task PrepareAsync() => await Task.Delay(1);
            }

            public sealed class OrderLoader
            {
                public async Task LoadAsync() => await Task.Delay(1);
            }
            """);

        Assert.Equal([11], result.Diagnostics.Where(d => d.Id == "CA2007").Select(d => d.StartLine).ToList());
    }

    [Fact]
    public async Task TestMethodsWithUnderscores_AreNotReportedByRL1003()
    {
        var result = await AnalyzeAsync("""
            public sealed class WorkOrderTests
            {
                [Fact]
                public void Create_should_set_initial_state() { }

                [Theory]
                public void Complete_should_throw_when_cancelled(int value) { }

                public void Helper_method() { }
            }
            """);

        Assert.Equal([9], result.Diagnostics.Where(d => d.Id == "RL1003").Select(d => d.StartLine).ToList());
    }

    [Fact]
    public async Task Declarations_MarkLambdaParametersAndInheritedNames()
    {
        var result = await AnalyzeAsync("""
            public sealed class AppDbContext : DbContext
            {
                protected override void OnModelCreating(ModelBuilder modelBuilder) =>
                    modelBuilder.Entity<Device>(b => b.Property(x => x.Name));

                private void Apply(ModelBuilder builder) { }
            }
            """);

        var declarations = result.Declarations;

        Assert.True(declarations.Single(d => d.Name == "OnModelCreating").IsOverride);
        Assert.True(declarations.Single(d => d.Name == "modelBuilder").IsOverride);
        Assert.True(declarations.Single(d => d.Name == "b").IsLambdaParameter);
        Assert.True(declarations.Single(d => d.Name == "x").IsLambdaParameter);
        Assert.False(declarations.Single(d => d.Name == "Apply").IsOverride);
        Assert.False(declarations.Single(d => d.Name == "builder").IsLambdaParameter);
    }

    [Fact]
    public async Task Declarations_MarkTestMethodsAndTheEntryPoint()
    {
        var result = await AnalyzeAsync("""
            public static class Program
            {
                public static void Main(string[] args) { }
            }

            public sealed class OrderTests
            {
                [OneTimeSetUp]
                public Task PrepareAsync() => Task.CompletedTask;

                [Test]
                public async Task ShouldCreateOrder() => await Task.Delay(1);

                public void Helper() { }

                private static Order Pending() => new();

                private sealed class Fixture
                {
                    internal Order Shipped() => new();
                }
            }

            public sealed class OrderService
            {
                private static Order Draft() => new();
            }
            """);

        var declarations = result.Declarations;
        Assert.True(declarations.Single(d => d.Name == "Main").IsOverride);
        Assert.True(declarations.Single(d => d.Name == "args").IsOverride);
        Assert.True(declarations.Single(d => d.Name == "PrepareAsync").IsTestMethod);
        Assert.True(declarations.Single(d => d.Name == "ShouldCreateOrder").IsTestMethod);
        Assert.False(declarations.Single(d => d.Name == "Helper").IsTestMethod);

        // 測試類別（含巢狀類別）中非 public 的方法是測試輔助方法；public 方法、生產類別的方法不是。
        Assert.True(declarations.Single(d => d.Name == "Pending").IsTestHelper);
        Assert.True(declarations.Single(d => d.Name == "Shipped").IsTestHelper);
        Assert.False(declarations.Single(d => d.Name == "Helper").IsTestHelper);
        Assert.False(declarations.Single(d => d.Name == "ShouldCreateOrder").IsTestHelper);
        Assert.False(declarations.Single(d => d.Name == "Draft").IsTestHelper);
    }

    [Fact]
    public async Task Declarations_MarkEventHandlers()
    {
        var result = await new RoslynCodeAnalyzer().AnalyzeAsync("A.cs", """
            public sealed class ImportForm
            {
                private void OnImportClicked(object sender, EventArgs e) { }
                private void SaveButton_Click(object? sender, RoutedEventArgs e) { }
                private void OnImport(object state) { }
                private void Handle(string sender, EventArgs e) { }
            }
            """, CancellationToken.None);

        var declarations = result.Declarations.Where(d => d.Kind == DeclarationKind.Method).ToDictionary(d => d.Name);
        Assert.True(declarations["OnImportClicked"].IsEventHandler);
        Assert.True(declarations["SaveButton_Click"].IsEventHandler);
        Assert.False(declarations["OnImport"].IsEventHandler);
        Assert.False(declarations["Handle"].IsEventHandler);
    }

    [Fact]
    public async Task Declarations_IncludeFieldsWithTheirTypes()
    {
        var result = await AnalyzeAsync("""
            public sealed class CacheReader(ICacheClient cacheClient)
            {
                private readonly ICacheClient _cacheClient = cacheClient;
                private static readonly TimeSpan s_timeout = TimeSpan.FromSeconds(5), s_retryDelay = TimeSpan.Zero;
            }
            """);

        var fields = result.Declarations.Where(d => d.Kind == DeclarationKind.Field).Select(d => $"{d.Name}:{d.TypeName}:{d.Line}").ToList();
        Assert.Equal(["_cacheClient:ICacheClient:3", "s_timeout:TimeSpan:4", "s_retryDelay:TimeSpan:4"], fields);
    }

    [Fact]
    public async Task LocksOnWeakIdentityObjects_AreReportedByCA2002()
    {
        var result = await AnalyzeAsync("""
            public sealed class Counter
            {
                private readonly object _sync = new();
                private int _count;

                public void IncrementThis()
                {
                    lock (this)
                    {
                        _count++;
                    }
                }

                public void IncrementType()
                {
                    lock (typeof(Counter))
                    {
                        _count++;
                    }
                }

                public void IncrementString()
                {
                    lock ("counter")
                    {
                        _count++;
                    }
                }

                public void Increment()
                {
                    lock (_sync)
                    {
                        _count++;
                    }
                }

                public void Abort(Thread thread) => thread.Abort();
            }
            """);

        // lock (this)、lock (typeof(...))、lock ("...") 由 CA2002 回報；鎖定專用的私有物件不回報。
        // Thread.Abort 已過時，由編譯器回報 SYSLIB0006（管理執行緒的最佳做法：不要用 Thread.Abort 結束其他執行緒）。
        Assert.Equal(
            ["CA2002:8", "CA2002:16", "CA2002:24", "SYSLIB0006:38"],
            result.Diagnostics.Select(d => $"{d.Id}:{d.StartLine}").ToList());
        Assert.All(result.Diagnostics.Where(d => d.Id == "CA2002"), d => Assert.Equal(FindingSeverity.Warning, d.Severity));
    }

    [Fact]
    public async Task NullableAnnotations_DoNotProduceWarnings()
    {
        // 新專案範本預設開啟 Nullable；單檔分析看不到專案設定，不能因為使用 string? 就回報 CS8632。
        // 但也不能回報 null 警告（例如 CS8602），因為不知道專案是否開啟 Nullable。
        var result = await AnalyzeAsync("""
            public sealed class Customer
            {
                public string? Nickname { get; set; }
                public int NicknameLength() => Nickname.Length;
            }
            """);

        Assert.Empty(result.Diagnostics);
    }

    [Theory]
    [InlineData("Customer", true)]
    [InlineData("customer", false)]
    [InlineData("Order_Item", false)]
    public void IsPascalCase(string name, bool expected) => Assert.Equal(expected, NamingAnalyzer.IsPascalCase(name));

    private static Task<CodeAnalysisResult> AnalyzeAsync(string code) =>
        Analyzer.AnalyzeAsync("Sample.cs", code, CancellationToken.None);
}
