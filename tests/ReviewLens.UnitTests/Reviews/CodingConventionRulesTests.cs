using System.Text.Json;
using ReviewLens.Application.Reviews;
using ReviewLens.Infrastructure.Reviews.Analysis;
using FindingSeverity = ReviewLens.Domain.Reviews.FindingSeverity;

namespace ReviewLens.UnitTests.Reviews;

/// <summary>C# 程式碼慣例規則（RL2001～RL2011）與 CA1031：每條規則都有違反與不違反的案例。</summary>
public sealed class CodingConventionRulesTests
{
    private const string CodingConventions = "docs/csharp/fundamentals/coding-style/coding-conventions.md";

    private static readonly RoslynCodeAnalyzer Analyzer = new();

    public static IEnumerable<object[]> RuleCaseIds => LoadCases().Where(c => c.RoslynRule is not null).Select(c => new object[] { c.Id });

    public static IEnumerable<object[]> CleanCaseIds => LoadCases().Where(c => c.Expected is null).Select(c => new object[] { c.Id });

    [Theory]
    [MemberData(nameof(RuleCaseIds))]
    public async Task ReviewEvaluationCase_IsReportedByRoslyn_OnExpectedLines(string id)
    {
        var testCase = LoadCases().Single(c => c.Id == id);

        var result = await AnalyzeAsync(string.Join('\n', testCase.Code));

        Assert.Contains(result.Diagnostics, d =>
            d.Id == testCase.RoslynRule &&
            d.StartLine <= testCase.Expected!.EndLine && d.EndLine >= testCase.Expected.StartLine);
    }

    public static IEnumerable<object[]> SuggestionCaseIds => LoadSuggestionCases().Select(c => new object[] { c.Id });

    /// <summary>
    /// 改善建議案例評估的是指定行上那個診斷的建議：診斷必須在那一行回報。
    /// CA 規則沒有規則產生的建議，交給 LLM 撰寫，因此 Suggestion 必須是空的（否則評估的不是 LLM）。
    /// </summary>
    [Theory]
    [MemberData(nameof(SuggestionCaseIds))]
    public async Task SuggestionCase_DiagnosticIsReportedOnItsLine(string id)
    {
        var testCase = LoadSuggestionCases().Single(c => c.Id == id);

        var result = await AnalyzeAsync(string.Join('\n', testCase.Code));

        var diagnostic = result.Diagnostics.FirstOrDefault(d => d.Id == testCase.DiagnosticId && d.StartLine == testCase.Line);
        Assert.True(diagnostic is not null, $"沒有 {testCase.DiagnosticId}@{testCase.Line}，實際：{string.Join(", ", result.Diagnostics.Select(d => $"{d.Id}@{d.StartLine}"))}");
        if (testCase.DiagnosticId.StartsWith("CA", StringComparison.Ordinal))
        {
            Assert.Null(diagnostic.Suggestion);
        }
    }

    [Theory]
    [MemberData(nameof(RuleCaseIds))]
    public async Task ReviewEvaluationCase_RlRulesProvideChineseSuggestion(string id)
    {
        var testCase = LoadCases().Single(c => c.Id == id);
        var result = await AnalyzeAsync(string.Join('\n', testCase.Code));

        Assert.All(result.Diagnostics.Where(d => d.Id.StartsWith("RL2", StringComparison.Ordinal)), d =>
            Assert.Matches(@"\p{IsCJKUnifiedIdeographs}", d.Suggestion!));
    }

    [Fact]
    public async Task RuleSuggestions_ContainConcreteFixes()
    {
        var result = await AnalyzeAsync("""
            public sealed class Samples
            {
                public string Greet(string name) => "Hello, {" + name + "!";

                public int Count(System.Int32 seed)
                {
                    int a = 1, b = 2;
                    var copy = Load();
                    foreach (var item in copy) { a += item.Length; }
                    return seed + a + b; // total
                }

                public string Read(string path)
                {
                    var reader = new StreamReader(path);
                    try { return reader.ReadLine() ?? ""; }
                    finally { reader.Dispose(); }
                }

                private static List<string> Load() => [];
            }
            """);

        string Suggestion(string id) => result.Diagnostics.Single(d => d.Id == id).Suggestion!;

        Assert.Contains("$\"Hello, {{{name}!\"", Suggestion("RL2007"));
        Assert.Contains("'System.Int32' 改為語言關鍵字 'int'", Suggestion("RL2001"));
        Assert.Contains("int a = 1;\nint b = 2;", Suggestion("RL2009"));
        Assert.Contains("List<string> copy = ...;", Suggestion("RL2003"));
        Assert.Contains("foreach (string item in copy)", Suggestion("RL2004"));
        Assert.Contains("// total", Suggestion("RL2010"));
        Assert.Contains("using var reader = new StreamReader(path);", Suggestion("RL2006"));
    }

    [Fact]
    public async Task OfficialRules_LeaveSuggestionToLlm_WhileNamingRulesSuggestTheNewName()
    {
        var result = await AnalyzeAsync("""
            public class order_service
            {
                public int Parse(string text)
                {
                    try { return int.Parse(text); }
                    catch (Exception) { return 0; }
                }
            }
            """);

        Assert.Null(result.Diagnostics.Single(d => d.Id == "CA1031").Suggestion);
        Assert.Equal("將型別 'order_service' 改為 'OrderService'，並一併更新所有使用到的地方。", result.Diagnostics.Single(d => d.Id == "RL1002").Suggestion);
    }

    [Fact]
    public async Task NamingRules_SuggestTheConventionalName()
    {
        var result = await AnalyzeAsync("""
            public interface dataStore { void save_order(int OrderId); }
            public sealed class Tracker
            {
                public static int defaultTimeout = 30;
                public const int MAX_ATTEMPTS = 3;
                private int Delay;
                private static int instanceCount;
                private static int _created;
                [ThreadStatic] private static int depth;
                private int m_total;
                private const int retryDelay = 100;
                public string display_name { get; set; } = "";

                public int Sum(int Count) => Delay + instanceCount + _created + depth + m_total + retryDelay + Count;
            }
            """);

        string Suggested(string name) =>
            result.Diagnostics.Single(d => d.Message.Contains($"'{name}'", StringComparison.Ordinal) && d.Id.StartsWith("RL100", StringComparison.Ordinal)).Suggestion!;

        Assert.Contains("'IDataStore'", Suggested("dataStore"));
        Assert.Contains("'SaveOrder'", Suggested("save_order"));
        Assert.Contains("'orderId'", Suggested("OrderId"));
        Assert.Contains("'DefaultTimeout'", Suggested("defaultTimeout"));
        Assert.Contains("'MaxAttempts'", Suggested("MAX_ATTEMPTS"));
        Assert.Contains("'_delay'", Suggested("Delay"));
        Assert.Equal("將 static 欄位 'instanceCount' 改為 's_instanceCount'，並一併更新所有使用到的地方。", Suggested("instanceCount"));
        Assert.Contains("'s_created'", Suggested("_created"));
        Assert.Contains("'t_depth'", Suggested("depth"));
        Assert.Contains("'_total'", Suggested("m_total"));
        Assert.Contains("'RetryDelay'", Suggested("retryDelay"));
        Assert.Contains("'DisplayName'", Suggested("display_name"));
        Assert.Contains("'count'", Suggested("Count"));
    }

    [Theory]
    [InlineData("user_service", "UserService")]
    [InlineData("saveOrder", "SaveOrder")]
    [InlineData("MAX_ATTEMPTS", "MaxAttempts")]
    [InlineData("m_Value", "Value")]
    [InlineData("_value", "Value")]
    [InlineData("s_count", "Count")]
    [InlineData("IOStream", "IOStream")]
    public void IdentifierNames_ToPascalCase(string name, string expected) =>
        Assert.Equal(expected, IdentifierNames.ToPascalCase(name));

    [Theory]
    [InlineData("OrderId", "orderId")]
    [InlineData("order_id", "orderId")]
    [InlineData("ID", "id")]
    [InlineData("IOStream", "ioStream")]
    [InlineData("URL", "url")]
    [InlineData("_Count", "count")]
    public void IdentifierNames_ToCamelCase(string name, string expected) =>
        Assert.Equal(expected, IdentifierNames.ToCamelCase(name));

    [Theory]
    [InlineData("Class", "class")]
    [InlineData("Event", "event")]
    [InlineData("Order", "Order")]
    [InlineData("_", "_")]
    public void IdentifierNames_RejectKeywordsAndUnchangedNames(string original, string suggested) =>
        Assert.Null(IdentifierNames.Validate(suggested, original));

    [Theory]
    [MemberData(nameof(CleanCaseIds))]
    public async Task ReviewEvaluationCleanCase_HasNoDiagnostics(string id)
    {
        var testCase = LoadCases().Single(c => c.Id == id);

        var result = await AnalyzeAsync(string.Join('\n', testCase.Code));

        Assert.Empty(result.Diagnostics);
    }

    [Fact]
    public async Task LanguageKeyword_RuntimeTypeNamesAreReported()
    {
        var result = await AnalyzeAsync("""
            using Number = System.Int32;

            public sealed class Counter
            {
                public System.Int32 Add(Int32 left, int right) => left + right;
                public string Empty() => String.Empty;
                public string Name() => nameof(Int64);
                public Number Same(Number value) => value;
            }
            """);

        Assert.Equal(
            ["RL2001:5:System.Int32", "RL2001:5:Int32", "RL2001:6:String"],
            result.Diagnostics.Where(d => d.Id == "RL2001").Select(d => $"{d.Id}:{d.StartLine}:{d.Message.Split('\'')[3]}").ToList());
        Assert.All(result.Diagnostics, d => Assert.Equal(FindingSeverity.Info, d.Severity));
        Assert.Contains(CodingConventions, result.Diagnostics[0].GuidelinePaths);
    }

    [Fact]
    public async Task UnsignedType_DeclarationsAreReported_ButExternalSignaturesAreNot()
    {
        // 介面本身決定簽章，所以回報（第 3 行）；實作介面的 Next、extern 方法與 StructLayout 結構不回報。
        var result = await AnalyzeAsync("""
            using System.Runtime.InteropServices;

            public interface ICounter { uint Next(); }

            public sealed class Counter : ICounter
            {
                public uint Quantity { get; set; }
                private ulong _total;
                public uint Next() => 1;
                public int Add(ushort value) { uint local = value; return (int)(local + _total); }

                [DllImport("kernel32.dll")]
                private static extern uint GetTickCount();
            }

            [StructLayout(LayoutKind.Sequential)]
            public struct Header { public uint Size; }
            """);

        Assert.Equal(
            ["RL2002:3", "RL2002:7", "RL2002:8", "RL2002:10", "RL2002:10"],
            result.Diagnostics.Where(d => d.Id == "RL2002").Select(d => $"{d.Id}:{d.StartLine}").ToList());
    }

    [Fact]
    public async Task Var_OnlyWhenTypeIsApparent()
    {
        var result = await AnalyzeAsync("""
            public sealed class Report
            {
                public int Count(List<string> items, object value)
                {
                    var list = new List<string>();
                    var text = "a";
                    var number = -1;
                    var cast = (string)value;
                    var maybe = value as string;
                    var anonymous = new { Id = 1 };
                    var adults = items.Where(i => i.Length > 1);
                    var copy = Load();
                    using var reader = new StringReader(text);
                    for (var i = 0; i < 1; i++) { }
                    return list.Count + copy.Count + number + cast.Length + (maybe?.Length ?? 0) + anonymous.Id + adults.Count();
                }

                private static List<string> Load() => [];
            }
            """);

        var finding = Assert.Single(result.Diagnostics, d => d.Id == "RL2003");
        Assert.Equal(12, finding.StartLine);
        Assert.Contains("'List<string>'", finding.Message);
    }

    [Fact]
    public async Task VarInForeach_IsReported_ButExplicitTypeAndAnonymousTypesAreNot()
    {
        var result = await AnalyzeAsync("""
            public sealed class Totals
            {
                public int Sum(List<int> values)
                {
                    int total = 0;
                    foreach (var value in values) { total += value; }
                    foreach (int value in values) { total += value; }
                    foreach (var item in values.Select(v => new { v })) { total += item.v; }
                    return total;
                }
            }
            """);

        var finding = Assert.Single(result.Diagnostics, d => d.Id == "RL2004");
        Assert.Equal(6, finding.StartLine);
        Assert.Contains("'int'", finding.Message);
    }

    [Fact]
    public async Task ConditionalLogicalOperator_ComparisonsAreReported_IntentionalNonShortCircuitIsNot()
    {
        var result = await AnalyzeAsync("""
            public sealed class Checks
            {
                public bool InRange(int value, int min, int max) => value >= min & value <= max;
                public bool Either(string text) => text == null | (text.Length == 0);
                public bool RunBoth() => StepOne() & StepTwo();
                public int Mask(int flags) => flags & 0x0F;
                public bool Valid(int value) => value >= 0 && value <= 10;

                private static bool StepOne() => true;
                private static bool StepTwo() => true;
            }
            """);

        Assert.Equal(
            ["RL2005:3:&&", "RL2005:4:||"],
            result.Diagnostics.Where(d => d.Id == "RL2005").Select(d => $"{d.Id}:{d.StartLine}:{d.Message.Split('\'')[1]}").ToList());
        Assert.All(result.Diagnostics, d => Assert.Equal(FindingSeverity.Warning, d.Severity));
    }

    [Fact]
    public async Task TryFinally_OnlyDispose_IsReported()
    {
        var result = await AnalyzeAsync("""
            public sealed class Files
            {
                private readonly StreamReader _shared = new("shared.txt");

                public string One(string path)
                {
                    var reader = new StreamReader(path);
                    try { return reader.ReadLine() ?? ""; }
                    finally { reader.Dispose(); }
                }

                public string Two(string path)
                {
                    StreamReader? reader = null;
                    try { reader = new StreamReader(path); return reader.ReadLine() ?? ""; }
                    finally { if (reader != null) { reader.Dispose(); } }
                }

                public string WithCatch(string path)
                {
                    var reader = new StreamReader(path);
                    try { return reader.ReadLine() ?? ""; }
                    catch (IOException) { return ""; }
                    finally { reader.Dispose(); }
                }

                public string MoreWork(string path)
                {
                    var reader = new StreamReader(path);
                    try { return reader.ReadLine() ?? ""; }
                    finally { reader.Dispose(); Console.WriteLine("done"); }
                }

                public string Field()
                {
                    try { return _shared.ReadLine() ?? ""; }
                    finally { _shared.Dispose(); }
                }
            }
            """);

        Assert.Equal(
            ["RL2006:8-9", "RL2006:15-16"],
            result.Diagnostics.Where(d => d.Id == "RL2006").Select(d => $"{d.Id}:{d.StartLine}-{d.EndLine}").ToList());
    }

    [Fact]
    public async Task StringConcatenation_ShortStringsAreReported_ConstantsAreNot()
    {
        var result = await AnalyzeAsync("""
            public sealed class Messages
            {
                private const string Prefix = "Order " + "service";

                public string Greet(string name) => "Hello, " + name + "!";
                public string Join(string left, string right) => left + right;
                public string Interpolated(string name) => $"Hello, {name}!";
                public string Constant() => Prefix + ": ready";
            }
            """);

        var finding = Assert.Single(result.Diagnostics, d => d.Id == "RL2007");
        Assert.Equal(5, finding.StartLine);
    }

    [Fact]
    public async Task StringAppendInLoop_IsReported_ForVariablesDeclaredOutsideTheLoop()
    {
        var result = await AnalyzeAsync("""
            public sealed class Joiner
            {
                private string _log = "";

                public string Join(IEnumerable<string> lines)
                {
                    string text = "";
                    foreach (string line in lines)
                    {
                        text += line;
                        _log = _log + line;
                        string row = "";
                        row += line;
                    }

                    text += "end";
                    return text + _log;
                }
            }
            """);

        Assert.Equal(
            ["RL2008:10:text", "RL2008:11:_log"],
            result.Diagnostics.Where(d => d.Id == "RL2008").Select(d => $"{d.Id}:{d.StartLine}:{d.Message.Split('\'')[1]}").ToList());
    }

    [Fact]
    public async Task MultipleDeclarationsPerLine_AreReported_ExceptForLoops()
    {
        var result = await AnalyzeAsync("""
            public sealed class Point3
            {
                private int _x, _y;

                public int Sum()
                {
                    int a = 1, b = 2;
                    int c = 3,
                        d = 4;
                    for (int i = 0, j = 1; i < j; i++) { }
                    return a + b + c + d + _x + _y;
                }
            }
            """);

        Assert.Equal(
            ["RL2009:3", "RL2009:7"],
            result.Diagnostics.Where(d => d.Id == "RL2009").Select(d => $"{d.Id}:{d.StartLine}").ToList());
    }

    [Fact]
    public async Task CommentAtEndOfLine_IsReported_SeparateLineCommentsAreNot()
    {
        var result = await AnalyzeAsync("""
            /// <summary>Calculates prices.</summary>
            public sealed class PriceCalculator
            {
                // Adds tax.
                public decimal WithTax(decimal price)
                {
                    /* Rate is fixed. */
                    return price * 1.05m; // add tax
                }

                #region Helpers // grouping
                public decimal Zero() => 0m; /* none */
                #endregion
            }
            """);

        Assert.Equal(
            ["RL2010:8", "RL2010:12"],
            result.Diagnostics.Where(d => d.Id == "RL2010").Select(d => $"{d.Id}:{d.StartLine}").ToList());
    }

    [Fact]
    public async Task CustomDelegate_IsReported_WhenFuncOrActionCanReplaceIt()
    {
        var result = await AnalyzeAsync("""
            public delegate int Transformer(int value);
            public delegate void Notify(string message, int level);
            public delegate void Tick();
            public delegate bool TryGet(string key, out int value);
            public delegate void Sum(params int[] values);
            """);

        Assert.Equal(
            ["Func<int, int>", "Action<string, int>", "Action"],
            result.Diagnostics.Where(d => d.Id == "RL2011").Select(d => d.Message.Split('\'')[1]).ToList());
    }

    [Fact]
    public async Task CatchGeneralException_IsReportedByCa1031()
    {
        var result = await AnalyzeAsync("""
            public sealed class Parser
            {
                public int ParseOrZero(string text)
                {
                    try { return int.Parse(text); }
                    catch (Exception) { return 0; }
                }

                public int ParseSpecific(string text)
                {
                    try { return int.Parse(text); }
                    catch (FormatException) { return 0; }
                }
            }
            """);

        var finding = Assert.Single(result.Diagnostics, d => d.Id == "CA1031");
        Assert.Equal(6, finding.StartLine);
        Assert.Equal(FindingSeverity.Warning, finding.Severity);
    }

    private static Task<CodeAnalysisResult> AnalyzeAsync(string code) =>
        Analyzer.AnalyzeAsync("Sample.cs", code, CancellationToken.None);

    private static List<GuidelineCase> LoadCases()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "ReviewEval", "cases.json");
        using var document = JsonDocument.Parse(File.ReadAllText(path));
        return document.RootElement.GetProperty("guidelineCases")
            .Deserialize<List<GuidelineCase>>(new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
    }

    private static List<SuggestionCase> LoadSuggestionCases()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "ReviewEval", "cases.json");
        using var document = JsonDocument.Parse(File.ReadAllText(path));
        return document.RootElement.GetProperty("suggestionCases")
            .Deserialize<List<SuggestionCase>>(new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
    }

    private sealed record SuggestionCase(string Id, IReadOnlyList<string> Code, string DiagnosticId, int Line);

    private sealed record GuidelineCase(string Id, string? RoslynRule, IReadOnlyList<string> Code, ExpectedLines? Expected);

    private sealed record ExpectedLines(int StartLine, int EndLine);
}
