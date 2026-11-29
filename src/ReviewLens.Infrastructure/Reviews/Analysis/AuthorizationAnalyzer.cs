using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace ReviewLens.Infrastructure.Reviews.Analysis;

/// <summary>
/// RL4001：[AllowAnonymous] 讓 [Authorize] 失效（ASP.NET Core MVC 授權文件的 Warning：
/// "If you combine [AllowAnonymous] and one or more [Authorize] attributes, the [Authorize] attributes are ignored."）。
/// 回報 Controller 加了 [AllowAnonymous] 時，Controller 本身或其中 action 的 [Authorize]；以及同一個 action 同時有兩者時的 [Authorize]。
/// Controller 加 [Authorize]、個別 action 加 [AllowAnonymous]（例如 Login）是文件說明的用法，不回報。
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class AuthorizationAnalyzer : DiagnosticAnalyzer
{
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => [ReviewLensRules.AllowAnonymousOverridesAuthorize];

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterSyntaxNodeAction(Analyze, SyntaxKind.ClassDeclaration);
    }

    private static void Analyze(SyntaxNodeAnalysisContext context)
    {
        foreach (var (attribute, target, allowAnonymousOn) in IgnoredAuthorizeAttributes((ClassDeclarationSyntax)context.Node))
        {
            context.ReportDiagnostic(Diagnostic.Create(
                ReviewLensRules.AllowAnonymousOverridesAuthorize, attribute.GetLocation(),
                ReviewLensRules.Suggest(
                    $"[AllowAnonymous] 會讓 '{target}' 的 [Authorize] 被忽略。移除 Controller 層級的 [AllowAnonymous]，只加在需要匿名存取的 action（例如 Login）上，[Authorize] 才會生效。"),
                target, allowAnonymousOn));
        }
    }

    /// <summary>Controller 中因 [AllowAnonymous] 而被忽略的 [Authorize]（套用對象與 [AllowAnonymous] 的位置）；查詢產生器也用來略過已由本規則檢查的授權規範。</summary>
    internal static IEnumerable<(AttributeSyntax Attribute, string Target, string AllowAnonymousOn)> IgnoredAuthorizeAttributes(ClassDeclarationSyntax type)
    {
        if (!RoslynGuidelineQueryBuilder.IsController(type))
        {
            yield break;
        }

        var controllerAllowsAnonymous = Attributes(type.AttributeLists, "AllowAnonymous").Any();
        if (controllerAllowsAnonymous)
        {
            foreach (var attribute in Attributes(type.AttributeLists, "Authorize"))
            {
                yield return (attribute, type.Identifier.ValueText, "the same controller");
            }
        }

        foreach (var method in type.Members.OfType<MethodDeclarationSyntax>())
        {
            var actionAllowsAnonymous = Attributes(method.AttributeLists, "AllowAnonymous").Any();
            if (!controllerAllowsAnonymous && !actionAllowsAnonymous)
            {
                continue;
            }

            foreach (var attribute in Attributes(method.AttributeLists, "Authorize"))
            {
                yield return (attribute, method.Identifier.ValueText,
                    actionAllowsAnonymous ? "the same action" : $"the controller '{type.Identifier.ValueText}'");
            }
        }
    }

    /// <summary>Controller 已要求授權：加了 [Authorize]，而且沒有 [AllowAnonymous]（否則 [Authorize] 會被忽略）。</summary>
    internal static bool RequiresAuthorization(ClassDeclarationSyntax controller) =>
        Attributes(controller.AttributeLists, "Authorize").Any() && !Attributes(controller.AttributeLists, "AllowAnonymous").Any();

    /// <summary>Controller 的 action 已要求授權：action 或 Controller 加了 [Authorize]，而且兩者都沒有 [AllowAnonymous]。</summary>
    internal static bool RequiresAuthorization(MethodDeclarationSyntax action) =>
        action.Parent is ClassDeclarationSyntax controller &&
        !Attributes(controller.AttributeLists, "AllowAnonymous").Any() && !Attributes(action.AttributeLists, "AllowAnonymous").Any() &&
        (Attributes(controller.AttributeLists, "Authorize").Any() || Attributes(action.AttributeLists, "Authorize").Any());

    private static IEnumerable<AttributeSyntax> Attributes(SyntaxList<AttributeListSyntax> lists, string name) =>
        lists.SelectMany(l => l.Attributes).Where(a => AttributeName(a.Name) == name || AttributeName(a.Name) == name + "Attribute");

    private static string AttributeName(NameSyntax name) => name switch
    {
        QualifiedNameSyntax q => q.Right.Identifier.ValueText,
        AliasQualifiedNameSyntax a => a.Name.Identifier.ValueText,
        SimpleNameSyntax s => s.Identifier.ValueText,
        _ => name.ToString(),
    };
}
