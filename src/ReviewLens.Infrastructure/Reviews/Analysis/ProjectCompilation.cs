using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using ReviewLens.Application.Reviews;

namespace ReviewLens.Infrastructure.Reviews.Analysis;

/// <summary>
/// 把呼叫端提供的專案設定（<see cref="ProjectSettings"/>）轉成 Roslyn 的設定：語言版本、Nullable、全域 using、NoWarn，
/// 以及 .editorconfig 的規則嚴重程度與分析器選項。只使用 Roslyn 解析文字的 API，不執行 MSBuild。
/// </summary>
internal static class ProjectCompilation
{
    /// <summary>
    /// 提交的檔案放在這個虛擬目錄下，.editorconfig 視為位於同一個目錄：<c>[*.cs]</c>、<c>[*Tests.cs]</c> 這類區段可以比對，
    /// 指定子資料夾的區段（例如 <c>[tests/**.cs]</c>）則不會（提交的檔案名稱不含路徑）。
    /// </summary>
    public const string ProjectDirectory = "/reviewlens/";

    /// <summary>Microsoft.NET.Sdk 的 ImplicitUsings（沒有提供 .csproj 時也使用這一組，讓省略 using 的現代 C# 程式碼可以解析）。</summary>
    private static readonly string[] SdkUsings =
    [
        "System", "System.Collections.Generic", "System.IO", "System.Linq", "System.Net.Http", "System.Threading", "System.Threading.Tasks",
    ];

    private static readonly string[] HostingUsings =
    [
        "Microsoft.Extensions.Configuration", "Microsoft.Extensions.DependencyInjection", "Microsoft.Extensions.Hosting", "Microsoft.Extensions.Logging",
    ];

    /// <summary>各 SDK 額外加入的 ImplicitUsings；未列出的 SDK 只有 <see cref="SdkUsings"/>。</summary>
    private static readonly IReadOnlyDictionary<string, string[]> SdkSpecificUsings = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
    {
        ["Microsoft.NET.Sdk.Web"] =
        [
            "System.Net.Http.Json", "Microsoft.AspNetCore.Builder", "Microsoft.AspNetCore.Hosting", "Microsoft.AspNetCore.Http",
            "Microsoft.AspNetCore.Routing", .. HostingUsings,
        ],
        ["Microsoft.NET.Sdk.Worker"] = HostingUsings,
    };

    public static string TreePath(string fileName) => ProjectDirectory + fileName;

    /// <summary>有頂層陳述式（Program.cs）時以可執行檔編譯，否則必然出現 CS8805。</summary>
    public static OutputKind OutputKindFor(IEnumerable<SyntaxTree> trees, CancellationToken cancellationToken) =>
        trees.Any(tree => tree.GetRoot(cancellationToken).ChildNodes().OfType<Microsoft.CodeAnalysis.CSharp.Syntax.GlobalStatementSyntax>().Any())
            ? OutputKind.ConsoleApplication
            : OutputKind.DynamicallyLinkedLibrary;

    /// <summary>LangVersion；沒有設定或無法辨識時使用最新版本。</summary>
    public static CSharpParseOptions ParseOptions(ProjectFileSettings? project) =>
        new(project?.LangVersion is { } text && LanguageVersionFacts.TryParse(text, out var version) ? version : LanguageVersion.Latest);

    /// <summary>
    /// 隱含的全域 using：ImplicitUsings 沒有關閉時加入 SDK 的那一組（未設定時也加入，因為可能定義在 Directory.Build.props），
    /// 再套用 <c>&lt;Using Include/Remove&gt;</c>。
    /// </summary>
    public static string GlobalUsings(ProjectFileSettings? project)
    {
        IEnumerable<ProjectUsing> usings = project?.ImplicitUsings == false
            ? []
            : SdkUsings.Concat(project?.Sdk is { } sdk ? SdkSpecificUsings.GetValueOrDefault(sdk, []) : []).Select(name => new ProjectUsing(name));
        if (project is not null)
        {
            usings = usings.Concat(project.Usings).Where(u => u.Alias is not null || u.IsStatic || !project.RemovedUsings.Contains(u.Namespace));
        }

        return string.Join('\n', usings.Distinct().Select(u => u switch
        {
            { Alias: { } alias } => $"global using {alias} = global::{u.Namespace};",
            { IsStatic: true } => $"global using static global::{u.Namespace};",
            _ => $"global using global::{u.Namespace};",
        }));
    }

    /// <summary>Nullable 沒有設定時只開啟註記：string? 不會產生 CS8632，也不會對沒有開啟 Nullable 的專案誤報 null 警告。</summary>
    public static NullableContextOptions Nullable(ProjectFileSettings? project) => project?.Nullable switch
    {
        NullableSetting.Enable => NullableContextOptions.Enable,
        NullableSetting.Disable => NullableContextOptions.Disable,
        NullableSetting.Warnings => NullableContextOptions.Warnings,
        _ => NullableContextOptions.Annotations,
    };

    /// <summary>預設啟用的規則，再套用 NoWarn（不回報）。</summary>
    public static ImmutableDictionary<string, ReportDiagnostic> DiagnosticOptions(
        IReadOnlyDictionary<string, ReportDiagnostic> enabledRules, ProjectFileSettings? project)
    {
        var options = enabledRules.ToImmutableDictionary().ToBuilder();
        foreach (var id in project?.NoWarn ?? [])
        {
            options[id] = ReportDiagnostic.Suppress;
        }

        return options.ToImmutable();
    }

    /// <summary>
    /// 以 .editorconfig 計算每個檔案的設定：<c>dotnet_diagnostic.*.severity</c> 由 <see cref="SyntaxTreeOptionsProvider"/> 套用，
    /// 其他選項（例如 <c>dotnet_analyzer_diagnostic.category-*.severity</c>、<c>dotnet_code_quality.*</c>）交給分析器。
    /// </summary>
    /// <param name="defaults">
    /// .editorconfig 沒有設定的規則使用的嚴重程度（預設啟用的規則）。這些規則不能放在編譯選項的 SpecificDiagnosticOptions：
    /// 那裡的設定（與 MSBuild 的 NoWarn 相同）優先於 .editorconfig，會讓 .editorconfig 無法調整它們。
    /// </param>
    public static (SyntaxTreeOptionsProvider TreeOptions, AnalyzerConfigOptionsProvider AnalyzerOptions) EditorConfig(
        string editorConfig, IEnumerable<SyntaxTree> trees, IReadOnlyDictionary<string, ReportDiagnostic> defaults)
    {
        var config = AnalyzerConfig.Parse(editorConfig, ProjectDirectory + ".editorconfig");
        var set = AnalyzerConfigSet.Create(ImmutableArray.Create(config));
        var results = trees.ToDictionary(tree => tree, tree => set.GetOptionsForSourcePath(tree.FilePath));
        return (new EditorConfigTreeOptions(results, defaults), new EditorConfigAnalyzerOptions(results));
    }

    private sealed class EditorConfigTreeOptions(
        IReadOnlyDictionary<SyntaxTree, AnalyzerConfigOptionsResult> results, IReadOnlyDictionary<string, ReportDiagnostic> defaults) : SyntaxTreeOptionsProvider
    {
        /// <summary><c>generated_code = true</c> 的檔案視為產生的程式碼，分析器不回報。</summary>
        public override GeneratedKind IsGenerated(SyntaxTree tree, CancellationToken cancellationToken) =>
            results.TryGetValue(tree, out var result) && result.AnalyzerOptions.TryGetValue("generated_code", out var value) && bool.TryParse(value, out var generated)
                ? generated ? GeneratedKind.MarkedGenerated : GeneratedKind.NotGenerated
                : GeneratedKind.Unknown;

        public override bool TryGetDiagnosticValue(SyntaxTree tree, string diagnosticId, CancellationToken cancellationToken, out ReportDiagnostic severity) =>
            results.TryGetValue(tree, out var result) && result.TreeOptions.TryGetValue(diagnosticId, out severity) ||
            defaults.TryGetValue(diagnosticId, out severity);

        public override bool TryGetGlobalDiagnosticValue(string diagnosticId, CancellationToken cancellationToken, out ReportDiagnostic severity)
        {
            severity = ReportDiagnostic.Default;
            return false;
        }
    }

    private sealed class EditorConfigAnalyzerOptions(IReadOnlyDictionary<SyntaxTree, AnalyzerConfigOptionsResult> results) : AnalyzerConfigOptionsProvider
    {
        private static readonly AnalyzerConfigOptions Empty = new DictionaryOptions(ImmutableDictionary<string, string>.Empty);

        public override AnalyzerConfigOptions GlobalOptions => Empty;

        public override AnalyzerConfigOptions GetOptions(SyntaxTree tree) =>
            results.TryGetValue(tree, out var result) ? new DictionaryOptions(result.AnalyzerOptions) : Empty;

        public override AnalyzerConfigOptions GetOptions(AdditionalText textFile) => Empty;
    }

    private sealed class DictionaryOptions(ImmutableDictionary<string, string> values) : AnalyzerConfigOptions
    {
        public override IEnumerable<string> Keys => values.Keys;

        public override bool TryGetValue(string key, [NotNullWhen(true)] out string? value) => values.TryGetValue(key, out value);
    }
}
