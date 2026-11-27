using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace ReviewLens.Infrastructure.Reviews.Analysis;

/// <summary>
/// RL1008：匈牙利命名法（設計指南 Word Choice：DO NOT use Hungarian notation）。
/// 檢查參數、區域變數與欄位；名稱以小寫前置詞開頭、緊接大寫字母，且前置詞與宣告型別對得上時才回報
/// （int iWeight、bool bExpress、string strName、decimal dRate）。前置詞與型別對不上（例如 string iPhone、Uri uTarget）不回報，交給 AI 判斷。
/// 覆寫、明確介面實作與 P/Invoke 的參數名稱不是自己取的，不回報。
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class HungarianNotationAnalyzer : DiagnosticAnalyzer
{
    /// <summary>前置詞與它代表的型別；同一個字母可能代表多種型別（b：bool／byte，d：double／decimal，f：bool／float）。</summary>
    private static readonly (string Prefix, Func<ITypeSymbol, bool> Matches)[] Prefixes =
    [
        ("str", Is(SpecialType.System_String)), ("sz", Is(SpecialType.System_String)), ("s", Is(SpecialType.System_String)),
        ("int", Is(SpecialType.System_Int32)), ("i", Is(SpecialType.System_Int32)),
        ("n", Is(SpecialType.System_Int16, SpecialType.System_Int32, SpecialType.System_Int64)),
        ("lng", Is(SpecialType.System_Int64)), ("l", Is(SpecialType.System_Int64)),
        ("bln", Is(SpecialType.System_Boolean)), ("bool", Is(SpecialType.System_Boolean)),
        ("b", Is(SpecialType.System_Boolean, SpecialType.System_Byte)),
        ("dbl", Is(SpecialType.System_Double)), ("dec", Is(SpecialType.System_Decimal)),
        ("d", Is(SpecialType.System_Double, SpecialType.System_Decimal)),
        ("flt", Is(SpecialType.System_Single)), ("f", Is(SpecialType.System_Boolean, SpecialType.System_Single)),
        ("chr", Is(SpecialType.System_Char)), ("ch", Is(SpecialType.System_Char)), ("c", Is(SpecialType.System_Char)),
        ("dt", Is(SpecialType.System_DateTime)),
        ("obj", Is(SpecialType.System_Object)), ("o", Is(SpecialType.System_Object)),
        ("arr", t => t is IArrayTypeSymbol),
        ("lst", t => t is INamedTypeSymbol { Name: "List", IsGenericType: true }),
        ("dict", t => t is INamedTypeSymbol { Name: "Dictionary", IsGenericType: true }),
    ];

    /// <summary>欄位命名慣例的前置詞（_camelCase、s_、t_、m_），比對匈牙利前置詞前先去掉。</summary>
    private static readonly string[] FieldMarkers = ["m_", "s_", "t_", "_"];

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => [ReviewLensRules.HungarianNotation];

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterSyntaxNodeAction(
            Analyze,
            SyntaxKind.Parameter, SyntaxKind.VariableDeclarator, SyntaxKind.ForEachStatement, SyntaxKind.SingleVariableDesignation);
    }

    private static void Analyze(SyntaxNodeAnalysisContext context)
    {
        var (identifier, symbol) = context.Node switch
        {
            ParameterSyntax p => (p.Identifier, context.SemanticModel.GetDeclaredSymbol(p, context.CancellationToken) as ISymbol),
            VariableDeclaratorSyntax v when v.Parent?.Parent is not EventFieldDeclarationSyntax =>
                (v.Identifier, context.SemanticModel.GetDeclaredSymbol(v, context.CancellationToken)),
            ForEachStatementSyntax f => (f.Identifier, context.SemanticModel.GetDeclaredSymbol(f, context.CancellationToken)),
            SingleVariableDesignationSyntax d => (d.Identifier, context.SemanticModel.GetDeclaredSymbol(d, context.CancellationToken)),
            _ => (default, null),
        };

        var type = symbol switch
        {
            IParameterSymbol parameter when !IsNamedElsewhere(parameter) => parameter.Type,
            ILocalSymbol local => local.Type,
            IFieldSymbol field => field.Type,
            _ => null,
        };
        if (type is null or IErrorTypeSymbol || identifier.IsMissing)
        {
            return;
        }

        var name = identifier.ValueText;
        var marker = symbol is IFieldSymbol ? FieldMarkers.FirstOrDefault(m => name.StartsWith(m, StringComparison.Ordinal)) ?? "" : "";
        var rest = name[marker.Length..];
        var underlying = type is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } nullable
            ? nullable.TypeArguments[0]
            : type;

        foreach (var (prefix, matches) in Prefixes)
        {
            if (rest.Length > prefix.Length && rest.StartsWith(prefix, StringComparison.Ordinal) && char.IsUpper(rest[prefix.Length]))
            {
                if (matches(underlying))
                {
                    var suggested = marker + char.ToLowerInvariant(rest[prefix.Length]) + rest[(prefix.Length + 1)..];
                    context.ReportDiagnostic(Diagnostic.Create(
                        ReviewLensRules.HungarianNotation, identifier.GetLocation(),
                        ReviewLensRules.Suggest($"移除型別前置詞 '{prefix}'，將 '{name}' 改為依意義命名，例如 '{suggested}'。"),
                        name, prefix, type.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat)));
                }

                return;
            }
        }
    }

    /// <summary>名稱來自基底或外部：覆寫、明確介面實作、extern 與 P/Invoke（DllImport／LibraryImport）的參數。</summary>
    private static bool IsNamedElsewhere(IParameterSymbol parameter) =>
        parameter.ContainingSymbol is IMethodSymbol method &&
        (method.IsOverride || method.IsExtern || method.ExplicitInterfaceImplementations.Length > 0 ||
         method.GetAttributes().Any(a => a.AttributeClass?.Name is "DllImportAttribute" or "LibraryImportAttribute"));

    private static Func<ITypeSymbol, bool> Is(params SpecialType[] types) => t => types.Contains(t.SpecialType);
}
