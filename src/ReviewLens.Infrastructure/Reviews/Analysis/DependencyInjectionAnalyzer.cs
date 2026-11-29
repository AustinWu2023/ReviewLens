using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace ReviewLens.Infrastructure.Reviews.Analysis;

/// <summary>
/// RL3001～RL3005：DbContext 生命週期與相依性注入（service-lifetimes、scoped-service、DI guidelines、
/// EF Core DbContext Lifetime、ASP.NET Core middleware）。
/// 單檔分析時使用者的 DbContext 衍生類別通常沒有定義，因此型別無法解析時依名稱判斷：
/// 名稱以 DbContext 結尾，或檔案 using Microsoft.EntityFrameworkCore 且名稱以 Context 結尾。
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class DependencyInjectionAnalyzer : DiagnosticAnalyzer
{
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
    [
        ReviewLensRules.DbContextInHostedService, ReviewLensRules.DbContextInMiddleware, ReviewLensRules.SingletonDbContext,
        ReviewLensRules.BuildServiceProviderWhileConfiguring, ReviewLensRules.StaticDbContext,
    ];

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterSyntaxNodeAction(AnalyzeType, SyntaxKind.ClassDeclaration, SyntaxKind.RecordDeclaration);
        context.RegisterSyntaxNodeAction(AnalyzeInvocation, SyntaxKind.InvocationExpression);
        context.RegisterSyntaxNodeAction(AnalyzeStaticMember, SyntaxKind.FieldDeclaration, SyntaxKind.PropertyDeclaration);
    }

    /// <summary>RL3001／RL3002：生命週期等同 singleton 的類別（hosted service、傳統 middleware）從建構子注入 DbContext。</summary>
    private static void AnalyzeType(SyntaxNodeAnalysisContext context)
    {
        var type = (TypeDeclarationSyntax)context.Node;
        var constructorParameters = ConstructorParameters(type).ToList();
        if (constructorParameters.Count == 0)
        {
            return;
        }

        var rule = IsHostedService(type) ? ReviewLensRules.DbContextInHostedService
            : IsConventionalMiddleware(type, constructorParameters) ? ReviewLensRules.DbContextInMiddleware
            : null;
        if (rule is null)
        {
            return;
        }

        foreach (var parameter in constructorParameters)
        {
            if (parameter.Type is { } typeSyntax && IsDbContext(context, typeSyntax))
            {
                var contextType = typeSyntax.ToString();
                var suggestion = rule == ReviewLensRules.DbContextInHostedService
                    ? $"Hosted service 註冊為 singleton，不要從建構子注入 '{contextType}'。改為注入 IServiceScopeFactory，每次工作以 CreateAsyncScope() 建立 scope 再取得 {contextType}；或注入 IDbContextFactory<{contextType}>，每次工作各建立一個 DbContext。"
                    : $"Middleware 在應用程式啟動時只建構一次，不要從建構子注入 '{contextType}'。將 {contextType} 移到 InvokeAsync 方法的參數，由 DI 依每個請求的 scope 提供。";
                context.ReportDiagnostic(Diagnostic.Create(
                    rule, parameter.GetLocation(), ReviewLensRules.Suggest(suggestion), contextType, type.Identifier.ValueText));
            }
        }
    }

    /// <summary>RL3003：DbContext 註冊為 singleton；RL3004：設定服務時呼叫 BuildServiceProvider。</summary>
    private static void AnalyzeInvocation(SyntaxNodeAnalysisContext context)
    {
        var invocation = (InvocationExpressionSyntax)context.Node;
        if (invocation.Expression is not MemberAccessExpressionSyntax member)
        {
            return;
        }

        switch (member.Name)
        {
            case GenericNameSyntax { Identifier.ValueText: "AddDbContext" } when RegistersSingletonContext(context, invocation):
                ReportSingleton(context, invocation, "將 AddDbContext 的 contextLifetime 改回預設的 ServiceLifetime.Scoped（每個請求一個 DbContext）；需要在 singleton 中使用時，改用 AddDbContextFactory 註冊，並在每次工作建立 DbContext。");
                break;
            case GenericNameSyntax { Identifier.ValueText: "AddSingleton", TypeArgumentList.Arguments: [var serviceType, ..] }
                when IsDbContext(context, serviceType):
                ReportSingleton(context, invocation, $"改用 AddDbContext<{serviceType}>() 註冊（預設為 scoped）；需要在 singleton 中使用時，改用 AddDbContextFactory<{serviceType}>()。");
                break;
            case { Identifier.ValueText: "BuildServiceProvider" } when IsServiceCollectionBeingConfigured(context, member.Expression):
                context.ReportDiagnostic(Diagnostic.Create(
                    ReviewLensRules.BuildServiceProviderWhileConfiguring, invocation.GetLocation(),
                    ReviewLensRules.Suggest("不要在註冊服務時呼叫 BuildServiceProvider（會另外建立一個容器，singleton 可能被建立兩次）。需要其他服務來註冊時，改用接受 IServiceProvider 的多載，例如 services.AddSingleton<IFoo>(sp => new Foo(sp.GetRequiredService<IBar>()))。"),
                    member.Expression.ToString()));
                break;
        }
    }

    /// <summary>RL3005：static 的 DbContext 欄位或屬性。</summary>
    private static void AnalyzeStaticMember(SyntaxNodeAnalysisContext context)
    {
        var (modifiers, typeSyntax, locations) = context.Node switch
        {
            FieldDeclarationSyntax f => (f.Modifiers, f.Declaration.Type, f.Declaration.Variables.Select(v => (v.Identifier.ValueText, v.Identifier.GetLocation()))),
            PropertyDeclarationSyntax p => (p.Modifiers, p.Type, [(p.Identifier.ValueText, p.Identifier.GetLocation())]),
            _ => (default, null!, []),
        };
        if (!modifiers.Any(SyntaxKind.StaticKeyword) || modifiers.Any(SyntaxKind.ConstKeyword) || !IsDbContext(context, typeSyntax))
        {
            return;
        }

        foreach (var (name, location) in locations)
        {
            context.ReportDiagnostic(Diagnostic.Create(
                ReviewLensRules.StaticDbContext, location,
                ReviewLensRules.Suggest($"DbContext 不是 thread-safe，而且設計成只用於一個工作單元，不要以 static 成員 '{name}' 共用。改由 DI 注入（AddDbContext，預設為 scoped），或注入 IDbContextFactory<{typeSyntax}> 在每次工作建立並處置。"),
                name, typeSyntax.ToString()));
        }
    }

    private static void ReportSingleton(SyntaxNodeAnalysisContext context, InvocationExpressionSyntax invocation, string suggestion) =>
        context.ReportDiagnostic(Diagnostic.Create(
            ReviewLensRules.SingletonDbContext, invocation.GetLocation(), ReviewLensRules.Suggest(suggestion)));

    /// <summary>主要建構子與一般建構子（不含 static 建構子）的參數。</summary>
    private static IEnumerable<ParameterSyntax> ConstructorParameters(TypeDeclarationSyntax type) =>
        (type.ParameterList?.Parameters ?? [])
            .Concat(type.Members.OfType<ConstructorDeclarationSyntax>()
                .Where(c => !c.Modifiers.Any(SyntaxKind.StaticKeyword))
                .SelectMany(c => c.ParameterList.Parameters));

    /// <summary>AddHostedService 一律註冊為 singleton：繼承 BackgroundService 或實作 IHostedService。</summary>
    private static bool IsHostedService(TypeDeclarationSyntax type) =>
        type.BaseList?.Types.Any(b => SimpleName(b.Type) is "BackgroundService" or "IHostedService") == true;

    /// <summary>傳統 middleware：建構子有 RequestDelegate 參數，且有 Invoke／InvokeAsync 方法（IMiddleware 由 DI 依註冊的生命週期建立，不在此列）。</summary>
    private static bool IsConventionalMiddleware(TypeDeclarationSyntax type, IEnumerable<ParameterSyntax> constructorParameters) =>
        constructorParameters.Any(p => p.Type is { } t && SimpleName(t) == "RequestDelegate") &&
        type.Members.OfType<MethodDeclarationSyntax>().Any(m => m.Identifier.ValueText is "Invoke" or "InvokeAsync");

    /// <summary>
    /// AddDbContext 的 contextLifetime 為 ServiceLifetime.Singleton（optionsLifetime 為 singleton 沒有問題）。
    /// 能解析方法時依參數名稱對應；無法解析時看具名引數 contextLifetime，或第一個 ServiceLifetime 引數。
    /// </summary>
    private static bool RegistersSingletonContext(SyntaxNodeAnalysisContext context, InvocationExpressionSyntax invocation)
    {
        var arguments = invocation.ArgumentList.Arguments;
        if (context.SemanticModel.GetSymbolInfo(invocation, context.CancellationToken).Symbol is IMethodSymbol method)
        {
            var parameters = method.ReducedFrom?.Parameters.Skip(1).ToImmutableArray() ?? method.Parameters;
            for (var i = 0; i < arguments.Count; i++)
            {
                var name = arguments[i].NameColon?.Name.Identifier.ValueText ?? (i < parameters.Length ? parameters[i].Name : null);
                if (name == "contextLifetime")
                {
                    return IsSingletonLifetime(arguments[i].Expression);
                }
            }

            return false;
        }

        var named = arguments.FirstOrDefault(a => a.NameColon?.Name.Identifier.ValueText == "contextLifetime");
        var lifetime = named ?? arguments.FirstOrDefault(a => a.NameColon is null && IsLifetimeValue(a.Expression));
        return lifetime is not null && IsSingletonLifetime(lifetime.Expression);
    }

    private static bool IsLifetimeValue(ExpressionSyntax expression) =>
        expression is MemberAccessExpressionSyntax { Expression: var owner } && SimpleName(owner) == "ServiceLifetime";

    private static bool IsSingletonLifetime(ExpressionSyntax expression) =>
        expression is MemberAccessExpressionSyntax { Name.Identifier.ValueText: "Singleton" } m && IsLifetimeValue(m);

    /// <summary>
    /// 正在設定中的 IServiceCollection：builder.Services 這類 .Services 成員，或方法參數（ConfigureServices(IServiceCollection services)、
    /// AddXxx(this IServiceCollection services)）。區域變數（例如主控台程式 new ServiceCollection() 之後建立容器）不回報。
    /// </summary>
    private static bool IsServiceCollectionBeingConfigured(SyntaxNodeAnalysisContext context, ExpressionSyntax receiver) =>
        receiver switch
        {
            MemberAccessExpressionSyntax { Name.Identifier.ValueText: "Services" } => true,
            IdentifierNameSyntax identifier => context.SemanticModel.GetSymbolInfo(identifier, context.CancellationToken).Symbol is IParameterSymbol
            {
                Type: var type,
            } && (type is IErrorTypeSymbol || type.Name == "IServiceCollection" ||
                  type.AllInterfaces.Any(i => i.Name == "IServiceCollection")),
            _ => false,
        };

    /// <summary>型別是 DbContext 或其衍生類別；無法解析時依名稱判斷（見類別說明）。</summary>
    private static bool IsDbContext(SyntaxNodeAnalysisContext context, TypeSyntax typeSyntax)
    {
        var symbol = context.SemanticModel.GetTypeInfo(typeSyntax, context.CancellationToken).Type;
        if (symbol is not null and not IErrorTypeSymbol)
        {
            for (var current = symbol; current is not null; current = current.BaseType)
            {
                if (current.Name == "DbContext" && current.ContainingNamespace?.ToDisplayString() == "Microsoft.EntityFrameworkCore")
                {
                    return true;
                }
            }

            return false;
        }

        var name = SimpleName(typeSyntax);
        return name.EndsWith("DbContext", StringComparison.Ordinal) ||
               (name.EndsWith("Context", StringComparison.Ordinal) && UsesEntityFrameworkCore(typeSyntax.SyntaxTree, context.CancellationToken));
    }

    private static bool UsesEntityFrameworkCore(SyntaxTree tree, CancellationToken cancellationToken) =>
        tree.GetCompilationUnitRoot(cancellationToken).Usings.Any(u => u.Name?.ToString() == "Microsoft.EntityFrameworkCore");

    private static string SimpleName(TypeSyntax type) => type switch
    {
        QualifiedNameSyntax q => q.Right.Identifier.ValueText,
        GenericNameSyntax g => g.Identifier.ValueText,
        IdentifierNameSyntax i => i.Identifier.ValueText,
        NullableTypeSyntax n => SimpleName(n.ElementType),
        AliasQualifiedNameSyntax a => a.Name.Identifier.ValueText,
        _ => type.ToString(),
    };

    private static string SimpleName(ExpressionSyntax expression) => expression switch
    {
        TypeSyntax type => SimpleName(type),
        MemberAccessExpressionSyntax m => m.Name.Identifier.ValueText,
        _ => expression.ToString(),
    };
}
