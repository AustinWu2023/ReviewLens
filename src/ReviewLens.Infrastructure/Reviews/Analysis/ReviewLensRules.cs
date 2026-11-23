using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace ReviewLens.Infrastructure.Reviews.Analysis;

/// <summary>
/// ReviewLens 自訂規則（RL 開頭）。官方分析器沒有涵蓋、但知識庫有對應官方文件的情況，
/// 以 Roslyn 分析器實作，結果同樣是可確認的診斷。
/// </summary>
public static class ReviewLensRules
{
    private const string Docs = "docs/standard/design-guidelines/";

    public static readonly DiagnosticDescriptor AsyncVoid = Rule(
        "RL0001", "Avoid async void methods",
        "Method '{0}' is async void; return Task instead unless it is an event handler",
        "Async");

    public static readonly DiagnosticDescriptor InterfacePrefix = Rule(
        "RL1001", "Interface names should start with I",
        "Interface '{0}' should be prefixed with the letter I, for example 'I{1}'",
        "Naming");

    public static readonly DiagnosticDescriptor TypePascalCase = Rule(
        "RL1002", "Type names should use PascalCase",
        "Type '{0}' should use PascalCase without underscores",
        "Naming");

    public static readonly DiagnosticDescriptor MemberPascalCase = Rule(
        "RL1003", "Method, property, and event names should use PascalCase",
        "{1} '{0}' should use PascalCase",
        "Naming");

    public static readonly DiagnosticDescriptor ParameterCamelCase = Rule(
        "RL1004", "Parameter names should use camelCase",
        "Parameter '{0}' should use camelCase without underscores",
        "Naming");

    /// <summary>設計指南：public／protected 欄位（含常數）使用 PascalCase，不加前綴。</summary>
    public static readonly DiagnosticDescriptor PublicFieldPascalCase = Rule(
        "RL1005", "Public and protected field names should use PascalCase",
        "Field '{0}' should use PascalCase without a prefix or underscores",
        "Naming");

    /// <summary>
    /// C# 識別碼命名慣例（dotnet/docs 與 .NET Runtime 團隊）：私有／內部欄位用 _camelCase、static 用 s_、thread static 用 t_，常數用 PascalCase。
    /// 這是慣例而非設計指南，各團隊可以採用不同慣例，因此嚴重程度為 Info。
    /// </summary>
    public static readonly DiagnosticDescriptor PrivateFieldConvention = Rule(
        "RL1006", "Private and internal fields should follow the C# naming convention",
        "{1} '{0}' should use {2}",
        "Naming",
        DiagnosticSeverity.Info);

    /// <summary>各規則對應的官方文件（必須在 sources.json 白名單內）。</summary>
    public static readonly IReadOnlyDictionary<string, IReadOnlyList<string>> GuidelinePaths = new Dictionary<string, IReadOnlyList<string>>
    {
        ["RL0001"] = ["docs/csharp/asynchronous-programming/async-scenarios.md", "docs/csharp/asynchronous-programming/async-return-types.md"],
        ["RL1001"] = [Docs + "names-of-classes-structs-and-interfaces.md"],
        ["RL1002"] = [Docs + "capitalization-conventions.md", Docs + "names-of-classes-structs-and-interfaces.md"],
        ["RL1003"] = [Docs + "capitalization-conventions.md", Docs + "names-of-type-members.md"],
        ["RL1004"] = [Docs + "naming-parameters.md", Docs + "capitalization-conventions.md"],
        ["RL1005"] = [Docs + "names-of-type-members.md", Docs + "capitalization-conventions.md"],
        ["RL1006"] = ["docs/csharp/fundamentals/coding-style/identifier-names.md"],
    };

    public static ImmutableArray<DiagnosticAnalyzer> Analyzers { get; } = [new AsyncVoidAnalyzer(), new NamingAnalyzer()];

    private static DiagnosticDescriptor Rule(
        string id, string title, string message, string category, DiagnosticSeverity severity = DiagnosticSeverity.Warning) =>
        new(id, title, message, category, severity, isEnabledByDefault: true);
}

/// <summary>RL0001：async void 只應用於事件處理常式。</summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class AsyncVoidAnalyzer : DiagnosticAnalyzer
{
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => [ReviewLensRules.AsyncVoid];

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterSymbolAction(Analyze, SymbolKind.Method);
    }

    private static void Analyze(SymbolAnalysisContext context)
    {
        var method = (IMethodSymbol)context.Symbol;
        if (method is { IsAsync: true, ReturnsVoid: true } && !IsEventHandler(method) && method.Locations is [{ IsInSource: true } location, ..])
        {
            context.ReportDiagnostic(Diagnostic.Create(ReviewLensRules.AsyncVoid, location, method.Name));
        }
    }

    /// <summary>事件處理常式的簽章：(object sender, XxxEventArgs e)。單檔分析時 EventArgs 型別可能無法解析，所以也比對名稱。</summary>
    private static bool IsEventHandler(IMethodSymbol method) =>
        method.Parameters is [var sender, var args] &&
        sender.Type.SpecialType == SpecialType.System_Object &&
        (args.Type.Name.EndsWith("EventArgs", StringComparison.Ordinal) || InheritsEventArgs(args.Type));

    private static bool InheritsEventArgs(ITypeSymbol type)
    {
        for (var current = type; current is not null; current = current.BaseType)
        {
            if (current is { Name: "EventArgs", ContainingNamespace.Name: "System" })
            {
                return true;
            }
        }

        return false;
    }
}

/// <summary>RL1001～RL1006：.NET 命名設計指南與 C# 識別碼命名慣例的大小寫與前綴規則。</summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class NamingAnalyzer : DiagnosticAnalyzer
{
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
        [
            ReviewLensRules.InterfacePrefix, ReviewLensRules.TypePascalCase, ReviewLensRules.MemberPascalCase,
            ReviewLensRules.ParameterCamelCase, ReviewLensRules.PublicFieldPascalCase, ReviewLensRules.PrivateFieldConvention,
        ];

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterSymbolAction(AnalyzeType, SymbolKind.NamedType);
        context.RegisterSymbolAction(AnalyzeMember, SymbolKind.Method, SymbolKind.Property, SymbolKind.Event);
        context.RegisterSymbolAction(AnalyzeField, SymbolKind.Field);
    }

    private static void AnalyzeField(SymbolAnalysisContext context)
    {
        var field = (IFieldSymbol)context.Symbol;

        // 略過自動屬性的支援欄位、列舉成員（不在兩份文件的範圍內）與刻意命名為 _ 的欄位。
        if (field.IsImplicitlyDeclared || field.AssociatedSymbol is not null || field.ContainingType.TypeKind == TypeKind.Enum ||
            field.Name == "_" || SourceLocation(field) is not { } location)
        {
            return;
        }

        if (field.DeclaredAccessibility is Accessibility.Public or Accessibility.Protected or Accessibility.ProtectedOrInternal)
        {
            if (!IsPascalCase(field.Name))
            {
                context.ReportDiagnostic(Diagnostic.Create(ReviewLensRules.PublicFieldPascalCase, location, field.Name));
            }

            return;
        }

        var (kind, expected, follows) = field switch
        {
            { IsConst: true } => ("constant", "PascalCase", IsPascalCase(field.Name)),
            { IsStatic: true } when IsThreadStatic(field) => ("thread static field", "t_camelCase", HasPrefixedCamelCase(field.Name, "t_")),
            { IsStatic: true } => ("static field", "s_camelCase", HasPrefixedCamelCase(field.Name, "s_")),
            _ => ("field", "_camelCase", HasPrefixedCamelCase(field.Name, "_")),
        };

        if (!follows)
        {
            var access = field.DeclaredAccessibility switch
            {
                Accessibility.Internal => "Internal",
                Accessibility.ProtectedAndInternal => "Private protected",
                _ => "Private",
            };
            context.ReportDiagnostic(Diagnostic.Create(ReviewLensRules.PrivateFieldConvention, location, field.Name, $"{access} {kind}", expected));
        }
    }

    private static bool IsThreadStatic(IFieldSymbol field) =>
        field.GetAttributes().Any(a => a.AttributeClass?.Name == "ThreadStaticAttribute");

    private static bool HasPrefixedCamelCase(string name, string prefix) =>
        name.StartsWith(prefix, StringComparison.Ordinal) && IsCamelCase(name[prefix.Length..]);

    private static void AnalyzeType(SymbolAnalysisContext context)
    {
        var type = (INamedTypeSymbol)context.Symbol;
        if (type.IsImplicitlyDeclared || SourceLocation(type) is not { } location)
        {
            return;
        }

        if (type.TypeKind == TypeKind.Interface)
        {
            if (!(type.Name.Length >= 2 && type.Name[0] == 'I' && char.IsUpper(type.Name[1])))
            {
                context.ReportDiagnostic(Diagnostic.Create(ReviewLensRules.InterfacePrefix, location, type.Name, ToPascalCase(type.Name)));
            }

            return;
        }

        if (!IsPascalCase(type.Name))
        {
            context.ReportDiagnostic(Diagnostic.Create(ReviewLensRules.TypePascalCase, location, type.Name));
        }
    }

    private static void AnalyzeMember(SymbolAnalysisContext context)
    {
        var symbol = context.Symbol;
        if (symbol.IsImplicitlyDeclared || symbol.IsOverride || SourceLocation(symbol) is not { } location)
        {
            return;
        }

        // 只檢查一般方法；建構子、運算子、屬性存取子、明確介面實作等名稱不是自己取的。
        if (symbol is IMethodSymbol { MethodKind: not MethodKind.Ordinary } || IsExplicitImplementation(symbol))
        {
            return;
        }

        if (!IsPascalCase(symbol.Name))
        {
            var kind = symbol.Kind switch { SymbolKind.Property => "Property", SymbolKind.Event => "Event", _ => "Method" };
            context.ReportDiagnostic(Diagnostic.Create(ReviewLensRules.MemberPascalCase, location, symbol.Name, kind));
        }

        if (symbol is IMethodSymbol method)
        {
            foreach (var parameter in method.Parameters)
            {
                if (parameter.Name != "_" && !IsCamelCase(parameter.Name) && SourceLocation(parameter) is { } parameterLocation)
                {
                    context.ReportDiagnostic(Diagnostic.Create(ReviewLensRules.ParameterCamelCase, parameterLocation, parameter.Name));
                }
            }
        }
    }

    private static bool IsExplicitImplementation(ISymbol symbol) => symbol switch
    {
        IMethodSymbol m => m.ExplicitInterfaceImplementations.Length > 0,
        IPropertySymbol p => p.ExplicitInterfaceImplementations.Length > 0,
        IEventSymbol e => e.ExplicitInterfaceImplementations.Length > 0,
        _ => false,
    };

    private static Location? SourceLocation(ISymbol symbol) =>
        symbol.Locations is [{ IsInSource: true } location, ..] ? location : null;

    public static bool IsPascalCase(string name) => name.Length > 0 && char.IsUpper(name[0]) && !name.Contains('_');

    public static bool IsCamelCase(string name) => name.Length > 0 && char.IsLower(name[0]) && !name.Contains('_');

    private static string ToPascalCase(string name) => name.Length == 0 ? name : char.ToUpperInvariant(name[0]) + name[1..];
}
