using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace ReviewLens.Infrastructure.Reviews.Analysis;

/// <summary>
/// RL5001：記憶體快取的項目只設定滑動期限（ASP.NET Core 記憶體快取文件：
/// "A cached item set with only a sliding expiration is at risk of never expiring."，應同時設定絕對期限）。
/// 依同一個成員中的設定對象分組：同一個選項物件或快取項目（例如 options、entry、new MemoryCacheEntryOptions().SetSlidingExpiration(...) 的串接）
/// 設定了 SlidingExpiration，卻沒有設定 AbsoluteExpiration／AbsoluteExpirationRelativeToNow 時回報。
/// 只看語法；DistributedCacheEntryOptions（分散式快取）不在文件的範圍內，不回報。
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class CachingAnalyzer : DiagnosticAnalyzer
{
    private const string Sliding = "SlidingExpiration";

    private static readonly HashSet<string> AbsoluteProperties = new(StringComparer.Ordinal) { "AbsoluteExpiration", "AbsoluteExpirationRelativeToNow" };

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => [ReviewLensRules.SlidingExpirationOnly];

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterSyntaxNodeAction(
            Analyze, SyntaxKind.MethodDeclaration, SyntaxKind.ConstructorDeclaration, SyntaxKind.PropertyDeclaration, SyntaxKind.LocalFunctionStatement);
    }

    private static void Analyze(SyntaxNodeAnalysisContext context)
    {
        // 巢狀的區域函式另外分析，這裡略過，避免重複回報。
        var settings = ExpirationSettings(context.Node)
            .Where(s => s.Node.Ancestors().FirstOrDefault(a => a is MemberDeclarationSyntax or LocalFunctionStatementSyntax) == context.Node)
            .ToList();
        var distributed = DistributedOptionNames(context.Node);
        foreach (var group in settings.GroupBy(s => s.Target).Where(g => !distributed.Contains(g.Key)))
        {
            if (group.Any(s => !s.IsSliding))
            {
                continue;
            }

            foreach (var setting in group)
            {
                context.ReportDiagnostic(Diagnostic.Create(
                    ReviewLensRules.SlidingExpirationOnly, setting.Node.GetLocation(),
                    ReviewLensRules.Suggest("只設定滑動期限時，項目只要一直被存取就永遠不會過期，可能一直提供舊資料。同時設定絕對期限（例如 AbsoluteExpirationRelativeToNow 或 SetAbsoluteExpiration），讓項目最晚在固定時間後重新載入。"),
                    group.Key.StartsWith('#') ? "the cache entry" : $"'{group.Key}'"));
            }
        }
    }

    /// <summary>期限的設定：屬性指派（entry.SlidingExpiration = ...、物件初始設定式）與 SetSlidingExpiration／SetAbsoluteExpiration 呼叫。</summary>
    private static IEnumerable<(SyntaxNode Node, string Target, bool IsSliding)> ExpirationSettings(SyntaxNode scope)
    {
        foreach (var node in scope.DescendantNodes())
        {
            switch (node)
            {
                case AssignmentExpressionSyntax { Left: MemberAccessExpressionSyntax { Name.Identifier.ValueText: var name } member } assignment
                    when IsExpiration(name):
                    yield return (assignment, Target(member.Expression), name == Sliding);
                    break;
                case AssignmentExpressionSyntax { Left: IdentifierNameSyntax { Identifier.ValueText: var name }, Parent: InitializerExpressionSyntax { Parent: BaseObjectCreationExpressionSyntax creation } } assignment
                    when IsExpiration(name):
                    yield return (assignment, Target(creation), name == Sliding);
                    break;
                case InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax { Name.Identifier.ValueText: "SetSlidingExpiration" or "SetAbsoluteExpiration" } member } invocation:
                    yield return (invocation, Target(member.Expression), member.Name.Identifier.ValueText == "SetSlidingExpiration");
                    break;
            }
        }
    }

    private static bool IsExpiration(string name) => name == Sliding || AbsoluteProperties.Contains(name);

    /// <summary>
    /// 設定的對象：變數或參數名稱（entry、options）；串接呼叫回到最前面的物件；新建立的物件若指派給變數，以變數名稱表示，
    /// 否則以物件的位置表示（# 開頭）。
    /// </summary>
    private static string Target(ExpressionSyntax expression) => expression switch
    {
        InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax member } => Target(member.Expression),
        ParenthesizedExpressionSyntax p => Target(p.Expression),
        BaseObjectCreationExpressionSyntax creation => CreationTarget(creation),
        ThisExpressionSyntax => "this",
        _ => expression.ToString(),
    };

    /// <summary>新建立的物件（含其後的串接呼叫）指派給的變數；沒有指派時以物件的位置表示。</summary>
    private static string CreationTarget(BaseObjectCreationExpressionSyntax creation)
    {
        SyntaxNode current = creation;
        while (current.Parent is MemberAccessExpressionSyntax { Expression: var e } && e == current ||
               current.Parent is InvocationExpressionSyntax { Expression: var i } && i == current ||
               current.Parent is ParenthesizedExpressionSyntax)
        {
            current = current.Parent;
        }

        return current.Parent switch
        {
            EqualsValueClauseSyntax { Parent: VariableDeclaratorSyntax declarator } => declarator.Identifier.ValueText,
            AssignmentExpressionSyntax { Left: IdentifierNameSyntax left } assignment when assignment.Right == current => left.Identifier.ValueText,
            _ => $"#{creation.SpanStart}",
        };
    }

    /// <summary>分散式快取的選項（DistributedCacheEntryOptions）：以這個型別宣告或建立的變數，以及沒有指派給變數的新物件。</summary>
    private static HashSet<string> DistributedOptionNames(SyntaxNode scope)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var node in scope.DescendantNodes())
        {
            if (node is VariableDeclarationSyntax declaration && IsDistributedOptions(declaration.Type))
            {
                names.UnionWith(declaration.Variables.Select(v => v.Identifier.ValueText));
            }
            else if (node is ParameterSyntax { Type: { } type } parameter && IsDistributedOptions(type))
            {
                names.Add(parameter.Identifier.ValueText);
            }
            else if (node is ObjectCreationExpressionSyntax { Type: var created } creation && IsDistributedOptions(created))
            {
                names.Add(CreationTarget(creation));
            }
        }

        return names;
    }

    private static bool IsDistributedOptions(TypeSyntax type) =>
        type.ToString().EndsWith("DistributedCacheEntryOptions", StringComparison.Ordinal);
}
