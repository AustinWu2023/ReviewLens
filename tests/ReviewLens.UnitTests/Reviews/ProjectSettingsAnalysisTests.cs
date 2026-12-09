using ReviewLens.Application.Reviews;
using ReviewLens.Infrastructure.Reviews.Analysis;
using FindingSeverity = ReviewLens.Domain.Reviews.FindingSeverity;

namespace ReviewLens.UnitTests.Reviews;

/// <summary>以真正的 Roslyn 確認 .csproj 與 .editorconfig 的設定確實套用到分析。</summary>
public sealed class ProjectSettingsAnalysisTests
{
    private static readonly RoslynCodeAnalyzer Analyzer = new();

    private const string NullDereference = """
        public sealed class Greeter
        {
            public int Length(string? name) => name.Length;
        }
        """;

    private const string AwaitWithoutConfigureAwait = """
        public sealed class Loader
        {
            public async Task LoadAsync() => await Task.Delay(1);
        }
        """;

    [Fact]
    public async Task NullableEnable_ReportsNullWarnings_DefaultDoesNot()
    {
        var withDefault = await AnalyzeAsync(NullDereference, settings: null);
        var withNullable = await AnalyzeAsync(NullDereference, Project("<PropertyGroup><Nullable>enable</Nullable></PropertyGroup>"));

        Assert.DoesNotContain(withDefault.Diagnostics, d => d.Id == "CS8602");
        Assert.Contains(withNullable.Diagnostics, d => d.Id == "CS8602" && d.Severity == FindingSeverity.Warning);
    }

    /// <summary>開啟 Nullable 時 var 的型別一律可為 null；建議的明確型別只在右側可能是 null 時才加上 ?。</summary>
    [Fact]
    public async Task NullableEnable_VarSuggestionsOnlyKeepNullableWhenMaybeNull()
    {
        const string code = """
            public sealed class Names
            {
                public int Total(List<string> names, List<string?> optional, Dictionary<string, string> map)
                {
                    var joined = string.Join(",", names);
                    var found = map.GetValueOrDefault("key");
                    foreach (var name in names) { }
                    foreach (var item in optional) { }
                    return joined.Length + (found?.Length ?? 0);
                }
            }
            """;

        var result = await AnalyzeAsync(code, Project("<PropertyGroup><Nullable>enable</Nullable></PropertyGroup>"));

        Assert.Equal(
            ["'string' for 'joined'", "'string?' for 'found'", "'string' for the foreach loop variable 'name'", "'string?' for the foreach loop variable 'item'"],
            result.Diagnostics.Where(d => d.Id is "RL2003" or "RL2004")
                .Select(d => System.Text.RegularExpressions.Regex.Match(d.Message, @"'[^']+' for (the foreach loop variable )?'\w+'").Value));
    }

    [Fact]
    public async Task NullableDisable_ReportsAnnotationOutsideNullableContext()
    {
        var result = await AnalyzeAsync(NullDereference, Project("<PropertyGroup><Nullable>disable</Nullable></PropertyGroup>"));

        Assert.Contains(result.Diagnostics, d => d.Id == "CS8632");
    }

    [Fact]
    public async Task NoWarn_SuppressesEnabledRule()
    {
        var withDefault = await AnalyzeAsync(AwaitWithoutConfigureAwait, settings: null);
        var withNoWarn = await AnalyzeAsync(AwaitWithoutConfigureAwait, Project("<PropertyGroup><NoWarn>$(NoWarn);CA2007</NoWarn></PropertyGroup>"));

        Assert.Contains(withDefault.Diagnostics, d => d.Id == "CA2007");
        Assert.DoesNotContain(withNoWarn.Diagnostics, d => d.Id == "CA2007");
    }

    [Fact]
    public async Task EditorConfig_SeverityNone_OverridesEnabledRule()
    {
        var result = await AnalyzeAsync(AwaitWithoutConfigureAwait, EditorConfig("""
            root = true

            [*.cs]
            dotnet_diagnostic.CA2007.severity = none
            """));

        Assert.DoesNotContain(result.Diagnostics, d => d.Id == "CA2007");
    }

    /// <summary>預設啟用的規則（CA2007 為 Info、CA1031 為 Warning）也能由 .editorconfig 調整嚴重程度。</summary>
    [Fact]
    public async Task EditorConfig_ChangesSeverityOfDefaultEnabledRules()
    {
        const string code = """
            public sealed class Loader
            {
                public async Task LoadAsync() => await Task.Delay(1);

                public void Run()
                {
                    try { Console.WriteLine(); } catch (Exception) { }
                }
            }
            """;

        var result = await AnalyzeAsync(code, EditorConfig("""
            [*.cs]
            dotnet_diagnostic.CA2007.severity = warning
            dotnet_diagnostic.CA1031.severity = error
            """));

        Assert.Equal(FindingSeverity.Warning, Assert.Single(result.Diagnostics, d => d.Id == "CA2007").Severity);
        Assert.Equal(FindingSeverity.Error, Assert.Single(result.Diagnostics, d => d.Id == "CA1031").Severity);
    }

    [Fact]
    public async Task NoWarn_TakesPrecedenceOverEditorConfig()
    {
        var settings = ProjectSettings.From(
            "<Project><PropertyGroup><NoWarn>CA2007</NoWarn></PropertyGroup></Project>",
            "[*.cs]\ndotnet_diagnostic.CA2007.severity = warning");

        var result = await AnalyzeAsync(AwaitWithoutConfigureAwait, settings);

        Assert.DoesNotContain(result.Diagnostics, d => d.Id == "CA2007");
    }

    [Fact]
    public async Task EditorConfig_SeverityWarning_EnablesRuleThatIsOffByDefault()
    {
        const string code = """
            public sealed class Calculator
            {
                private int _offset = 1;

                public int Add(int a, int b) => a + b;

                public int Offset() => _offset;
            }
            """;

        var withDefault = await AnalyzeAsync(code, settings: null);
        var withConfig = await AnalyzeAsync(code, EditorConfig("""
            [*.cs]
            dotnet_diagnostic.CA1822.severity = warning
            """));

        Assert.DoesNotContain(withDefault.Diagnostics, d => d.Id == "CA1822");
        var diagnostic = Assert.Single(withConfig.Diagnostics, d => d.Id == "CA1822");
        Assert.Equal(5, diagnostic.StartLine);
        Assert.Equal(FindingSeverity.Warning, diagnostic.Severity);
    }

    [Fact]
    public async Task EditorConfig_Silent_HidesReviewLensRule()
    {
        const string code = """
            public sealed class Page
            {
                public async void Load() => await Task.Delay(1);
            }
            """;

        var withDefault = await AnalyzeAsync(code, settings: null);
        var withConfig = await AnalyzeAsync(code, EditorConfig("""
            [*.cs]
            dotnet_diagnostic.RL0001.severity = silent
            """));

        Assert.Contains(withDefault.Diagnostics, d => d.Id == "RL0001");
        Assert.DoesNotContain(withConfig.Diagnostics, d => d.Id == "RL0001");
    }

    [Fact]
    public async Task EditorConfig_SectionsMatchFileName()
    {
        var settings = EditorConfig("""
            [*Tests.cs]
            dotnet_diagnostic.CA2007.severity = none
            """);

        var tests = await Analyzer.AnalyzeAsync([new SourceFile("LoaderTests.cs", AwaitWithoutConfigureAwait.Replace("Loader", "LoaderTests"))], settings, CancellationToken.None);
        var loader = await Analyzer.AnalyzeAsync([new SourceFile("Loader.cs", AwaitWithoutConfigureAwait)], settings, CancellationToken.None);

        Assert.DoesNotContain(tests[0].Diagnostics, d => d.Id == "CA2007");
        Assert.Contains(loader[0].Diagnostics, d => d.Id == "CA2007");
    }

    [Fact]
    public async Task EditorConfig_BulkCategorySeverity_IsPassedToAnalyzers()
    {
        const string code = """
            public sealed class Names
            {
                public bool Same(string a, string b) => a.ToLower() == b.ToLower();
            }
            """;

        var withConfig = await AnalyzeAsync(code, EditorConfig("""
            [*.cs]
            dotnet_analyzer_diagnostic.category-Globalization.severity = warning
            """));

        Assert.Contains(withConfig.Diagnostics, d => d.Id == "CA1304" || d.Id == "CA1311");
    }

    [Fact]
    public async Task LangVersion_ReportsFeaturesNotAvailableInOlderVersions()
    {
        const string code = """
            public sealed class Counter
            {
                public int Next(int? value)
                {
                    value ??= 0;
                    return value.Value + 1;
                }
            }
            """;

        var withDefault = await AnalyzeAsync(code, settings: null);
        var withOldVersion = await AnalyzeAsync(code, Project("<PropertyGroup><LangVersion>7.3</LangVersion></PropertyGroup>"));

        Assert.DoesNotContain(withDefault.Diagnostics, d => d.Severity == FindingSeverity.Error);
        var error = Assert.Single(withOldVersion.Diagnostics, d => d.Severity == FindingSeverity.Error);
        Assert.Equal(5, error.StartLine);
        Assert.Contains("7.3", error.Message, StringComparison.Ordinal);
    }

    /// <summary>Web SDK 的 using 需要 ASP.NET Core 共用架構（測試主機沒有載入），由整合測試確認。</summary>
    [Fact]
    public async Task WorkerSdk_AddsHostingImplicitUsings()
    {
        const string code = """
            public sealed class Job(ILogger<Job> logger, IConfiguration configuration)
            {
                public void Run() => logger.LogInformation("{Value}", configuration["Key"]);
            }
            """;

        var withDefault = await AnalyzeAsync(code, settings: null);
        var withWorkerSdk = await AnalyzeAsync(code, Project("", sdk: "Microsoft.NET.Sdk.Worker"));

        Assert.True(withDefault.SkippedDiagnostics > 0);
        Assert.Equal(0, withWorkerSdk.SkippedDiagnostics);
    }

    [Fact]
    public async Task ImplicitUsingsDisable_RemovesSdkUsings_AndUsingItemsAreApplied()
    {
        const string code = """
            public sealed class Geometry
            {
                public double Length(double x) => Sqrt(x);

                public Json.JsonSerializerOptions Options() => new();
            }
            """;

        var result = await AnalyzeAsync(code, Project("""
            <PropertyGroup><ImplicitUsings>disable</ImplicitUsings></PropertyGroup>
            <ItemGroup>
              <Using Include="System.Math" Static="true" />
              <Using Include="System.Text.Json" Alias="Json" />
            </ItemGroup>
            """));
        var withoutUsings = await AnalyzeAsync("public sealed class Store { public List<int> Items { get; } = []; }", Project(
            "<PropertyGroup><ImplicitUsings>disable</ImplicitUsings></PropertyGroup>"));

        Assert.Equal(0, result.SkippedDiagnostics);
        Assert.DoesNotContain(result.Diagnostics, d => d.Severity == FindingSeverity.Error);
        Assert.True(withoutUsings.SkippedDiagnostics > 0);
    }

    private static async Task<CodeAnalysisResult> AnalyzeAsync(string code, ProjectSettings? settings) =>
        (await Analyzer.AnalyzeAsync([new SourceFile("Sample.cs", code)], settings, CancellationToken.None))[0];

    private static ProjectSettings Project(string body, string sdk = "Microsoft.NET.Sdk") =>
        ProjectSettings.From($"""<Project Sdk="{sdk}">{body}</Project>""", editorConfig: null)!;

    private static ProjectSettings EditorConfig(string text) => ProjectSettings.From(projectFile: null, text)!;
}
