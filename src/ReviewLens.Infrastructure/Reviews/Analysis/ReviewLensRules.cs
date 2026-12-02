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

    /// <summary>設計指南：public／protected 欄位（含常數）使用 PascalCase，不加前置詞。</summary>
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

    /// <summary>設計指南 Names of Properties：不要有與 Get 方法同名的屬性（例如屬性 Count 與方法 GetCount），通常代表屬性其實應該是方法。</summary>
    public static readonly DiagnosticDescriptor PropertyMatchesGetMethod = Rule(
        "RL1007", "Don't have properties that match the name of Get methods",
        "Property '{0}' matches the name of the method '{1}'; keep only one of them",
        "Naming");

    /// <summary>
    /// 設計指南 Word Choice：不要使用匈牙利命名法。只回報前置詞與宣告型別對得上的情況（例如 int iWeight、string strName），
    /// 前置詞與型別對不上的寫法交給 AI 判斷。
    /// </summary>
    public static readonly DiagnosticDescriptor HungarianNotation = Rule(
        "RL1008", "Don't use Hungarian notation",
        "'{0}' uses Hungarian notation; the prefix '{1}' only repeats the type '{2}'",
        "Naming");

    // RL2001～RL2011：C# 程式碼慣例（coding-conventions.md）。這份文件是 dotnet/docs 團隊的慣例，
    // 各團隊可以採用不同慣例，因此風格類規則列為 Info；可能造成執行階段錯誤或效能問題的列為 Warning。

    public static readonly DiagnosticDescriptor LanguageKeyword = Rule(
        "RL2001", "Use the language keywords for data types instead of the runtime types",
        "Use the language keyword '{0}' instead of the runtime type '{1}'",
        "Style",
        DiagnosticSeverity.Info);

    public static readonly DiagnosticDescriptor UnsignedType = Rule(
        "RL2002", "Use int rather than unsigned types",
        "Use 'int' or 'long' rather than the unsigned type '{0}', unless the value is specific to unsigned data",
        "Style",
        DiagnosticSeverity.Info);

    public static readonly DiagnosticDescriptor VarTypeNotApparent = Rule(
        "RL2003", "Don't use var when the type isn't apparent from the right side of the assignment",
        "Use the explicit type '{1}' for '{0}'; the type isn't apparent from the right side of the assignment",
        "Style",
        DiagnosticSeverity.Info);

    public static readonly DiagnosticDescriptor VarInForeach = Rule(
        "RL2004", "Don't use implicit typing for the loop variable in foreach loops",
        "Use the explicit type '{1}' for the foreach loop variable '{0}' instead of var",
        "Style",
        DiagnosticSeverity.Info);

    public static readonly DiagnosticDescriptor ConditionalLogicalOperator = Rule(
        "RL2005", "Use && and || instead of & and | when you perform comparisons",
        "Use '{0}' instead of '{1}' when you perform comparisons; '{0}' short-circuits and doesn't evaluate the second expression when it isn't needed",
        "Reliability");

    public static readonly DiagnosticDescriptor UsingInsteadOfTryFinally = Rule(
        "RL2006", "Use a using statement instead of try-finally that only calls Dispose",
        "The finally block only calls Dispose on '{0}'; use a using statement instead",
        "Style",
        DiagnosticSeverity.Info);

    public static readonly DiagnosticDescriptor StringInterpolation = Rule(
        "RL2007", "Use string interpolation to concatenate short strings",
        "Use string interpolation instead of '+' to concatenate short strings",
        "Style",
        DiagnosticSeverity.Info);

    public static readonly DiagnosticDescriptor StringBuilderInLoop = Rule(
        "RL2008", "Use StringBuilder to append strings in loops",
        "String '{0}' is appended in a loop; use a System.Text.StringBuilder object instead",
        "Performance");

    public static readonly DiagnosticDescriptor OneDeclarationPerLine = Rule(
        "RL2009", "Write only one declaration per line",
        "Declare '{0}' on separate lines; write only one declaration per line",
        "Style",
        DiagnosticSeverity.Info);

    public static readonly DiagnosticDescriptor CommentOnSeparateLine = Rule(
        "RL2010", "Place the comment on a separate line, not at the end of a line of code",
        "Place the comment on a separate line, not at the end of a line of code",
        "Style",
        DiagnosticSeverity.Info);

    public static readonly DiagnosticDescriptor FuncAndActionDelegates = Rule(
        "RL2011", "Use Func<> and Action<> instead of defining delegate types",
        "Use '{1}' instead of defining the delegate type '{0}'",
        "Style",
        DiagnosticSeverity.Info);

    // RL3001～RL3005：DbContext 生命週期與相依性注入。違反時會在執行階段造成錯誤的狀態或並行存取 DbContext，列為 Warning。

    /// <summary>service-lifetimes（Scoped）與 scoped-service：hosted service 註冊為 singleton，不要從建構子注入 scoped 的 DbContext。</summary>
    public static readonly DiagnosticDescriptor DbContextInHostedService = Rule(
        "RL3001", "Don't inject a DbContext into a hosted service constructor",
        "'{0}' is injected into the constructor of the hosted service '{1}', which is a singleton; create a scope or use a DbContext factory per unit of work",
        "DependencyInjection");

    /// <summary>ASP.NET Core middleware（Per-request middleware dependencies）：傳統 middleware 只建構一次，scoped 服務應放在 InvokeAsync 的參數。</summary>
    public static readonly DiagnosticDescriptor DbContextInMiddleware = Rule(
        "RL3002", "Don't inject a DbContext into a middleware constructor",
        "'{0}' is injected into the constructor of the middleware '{1}', which is constructed once per application lifetime; add it to the InvokeAsync parameters",
        "DependencyInjection");

    /// <summary>EF Core DbContext Lifetime：DbContext 只用於一個工作單元、不是 thread-safe；AddDbContext 預設為 scoped。</summary>
    public static readonly DiagnosticDescriptor SingletonDbContext = Rule(
        "RL3003", "Don't register a DbContext as a singleton",
        "A DbContext is registered as a singleton; a DbContext is designed for a single unit of work and isn't thread-safe",
        "DependencyInjection");

    /// <summary>DI guidelines（Recommendations）：設定服務時避免呼叫 BuildServiceProvider，改用接受 IServiceProvider 的多載。</summary>
    public static readonly DiagnosticDescriptor BuildServiceProviderWhileConfiguring = Rule(
        "RL3004", "Avoid calls to BuildServiceProvider when configuring services",
        "BuildServiceProvider is called on '{0}' while services are being configured; use an overload that includes the IServiceProvider instead",
        "DependencyInjection");

    /// <summary>EF Core DbContext Lifetime（不是 thread-safe、一個工作單元）與 DI guidelines（避免 static 的狀態）：不要以 static 成員共用 DbContext。</summary>
    public static readonly DiagnosticDescriptor StaticDbContext = Rule(
        "RL3005", "Don't share a DbContext through a static member",
        "Static member '{0}' shares the DbContext '{1}' across threads and units of work",
        "DependencyInjection");

    // RL4001：授權。

    /// <summary>ASP.NET Core MVC 授權（[Authorize] attribute 的 Warning）：[AllowAnonymous] 與 [Authorize] 同時套用時，[Authorize] 會被忽略。</summary>
    public static readonly DiagnosticDescriptor AllowAnonymousOverridesAuthorize = Rule(
        "RL4001", "Don't combine [AllowAnonymous] with [Authorize]",
        "[Authorize] on '{0}' is ignored because [AllowAnonymous] is applied to {1}",
        "Security");

    // RL5001：快取。

    /// <summary>ASP.NET Core 記憶體快取：只設定滑動期限的項目，只要一直被存取就永遠不會過期，應同時設定絕對期限。</summary>
    public static readonly DiagnosticDescriptor SlidingExpirationOnly = Rule(
        "RL5001", "Combine a sliding expiration with an absolute expiration",
        "Only a sliding expiration is set for {0}; a cached item set with only a sliding expiration is at risk of never expiring",
        "Caching");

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
        ["RL1007"] = [Docs + "names-of-type-members.md"],
        ["RL1008"] = [Docs + "general-naming-conventions.md"],
        ["RL2001"] = [CodingConventions],
        ["RL2002"] = [CodingConventions],
        ["RL2003"] = [CodingConventions],
        ["RL2004"] = [CodingConventions],
        ["RL2005"] = [CodingConventions],
        ["RL2006"] = [CodingConventions],
        ["RL2007"] = [CodingConventions],
        ["RL2008"] = [CodingConventions],
        ["RL2009"] = [CodingConventions],
        ["RL2010"] = [CodingConventions],
        ["RL2011"] = [CodingConventions],
        ["RL3001"] = [ServiceLifetimes, "docs/core/extensions/scoped-service.md", DbContextLifetime],
        ["RL3002"] = ["aspnetcore/fundamentals/middleware/write.md", ServiceLifetimes],
        ["RL3003"] = [DbContextLifetime, ServiceLifetimes],
        ["RL3004"] = [DependencyInjectionGuidelines],
        ["RL3005"] = [DbContextLifetime, DependencyInjectionGuidelines],
        ["RL4001"] = ["aspnetcore/mvc/security/authorization/simple.md"],
        ["RL5001"] = ["aspnetcore/performance/caching/memory.md"],
    };

    public static ImmutableArray<DiagnosticAnalyzer> Analyzers { get; } =
        [
            new AsyncVoidAnalyzer(), new NamingAnalyzer(), new HungarianNotationAnalyzer(), new LanguageGuidelinesAnalyzer(), new StyleGuidelinesAnalyzer(),
            new DependencyInjectionAnalyzer(), new AuthorizationAnalyzer(), new CachingAnalyzer(),
        ];

    private const string CodingConventions = "docs/csharp/fundamentals/coding-style/coding-conventions.md";
    private const string ServiceLifetimes = "docs/core/extensions/dependency-injection/service-lifetimes.md";
    private const string DependencyInjectionGuidelines = "docs/core/extensions/dependency-injection/guidelines.md";
    private const string DbContextLifetime = "entity-framework/core/dbcontext-configuration/index.md";

    /// <summary>診斷屬性中「規則直接產生的修正方式」的鍵值。</summary>
    public const string SuggestionProperty = "ReviewLens.Suggestion";

    /// <summary>附上規則直接產生的修正方式（繁體中文），Review 會直接採用，不交給 LLM。</summary>
    public static ImmutableDictionary<string, string?> Suggest(string suggestion) =>
        ImmutableDictionary<string, string?>.Empty.Add(SuggestionProperty, suggestion);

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

/// <summary>RL1001～RL1007：.NET 命名設計指南與 C# 識別碼命名慣例的大小寫與前置詞規則，以及與 Get 方法同名的屬性。</summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class NamingAnalyzer : DiagnosticAnalyzer
{
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
        [
            ReviewLensRules.InterfacePrefix, ReviewLensRules.TypePascalCase, ReviewLensRules.MemberPascalCase,
            ReviewLensRules.ParameterCamelCase, ReviewLensRules.PublicFieldPascalCase, ReviewLensRules.PrivateFieldConvention,
            ReviewLensRules.PropertyMatchesGetMethod,
        ];

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterSymbolAction(AnalyzeType, SymbolKind.NamedType);
        context.RegisterSymbolAction(AnalyzeMember, SymbolKind.Method, SymbolKind.Property, SymbolKind.Event);
        context.RegisterSymbolAction(AnalyzeField, SymbolKind.Field);
        context.RegisterSymbolAction(AnalyzeGetMethodPairs, SymbolKind.NamedType);
    }

    /// <summary>
    /// RL1007：同一個型別中，屬性 X 與一般方法 GetX 同時存在（不論 GetX 有沒有參數，設計指南的例子 GetTextWriter(int value) 就有參數）。
    /// 只比對自己宣告的成員；略過索引子、覆寫與明確介面實作（名稱不是自己取的）。
    /// </summary>
    private static void AnalyzeGetMethodPairs(SymbolAnalysisContext context)
    {
        var type = (INamedTypeSymbol)context.Symbol;
        var members = type.GetMembers();
        var getMethods = members
            .OfType<IMethodSymbol>()
            .Where(m => m is { MethodKind: MethodKind.Ordinary, IsImplicitlyDeclared: false, IsOverride: false } && !IsExplicitImplementation(m))
            .Select(m => m.Name)
            .ToHashSet(StringComparer.Ordinal);

        foreach (var property in members.OfType<IPropertySymbol>())
        {
            if (property is { IsIndexer: false, IsImplicitlyDeclared: false, IsOverride: false } && !IsExplicitImplementation(property) &&
                getMethods.Contains("Get" + property.Name) && SourceLocation(property) is { } location)
            {
                var method = "Get" + property.Name;
                context.ReportDiagnostic(Diagnostic.Create(
                    ReviewLensRules.PropertyMatchesGetMethod, location,
                    ReviewLensRules.Suggest($"屬性 '{property.Name}' 與方法 '{method}' 只保留一個：取值簡單、沒有副作用時保留屬性；需要參數或耗時的計算時保留方法。"),
                    property.Name, method));
            }
        }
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
                context.ReportDiagnostic(Diagnostic.Create(
                    ReviewLensRules.PublicFieldPascalCase, location, Rename("欄位", field.Name, IdentifierNames.ToPascalCase(field.Name)), field.Name));
            }

            return;
        }

        var (kind, expected, follows, suggested) = field switch
        {
            { IsConst: true } => ("constant", "PascalCase", IsPascalCase(field.Name), IdentifierNames.ToPascalCase(field.Name)),
            { IsStatic: true } when IsThreadStatic(field) =>
                ("thread static field", "t_camelCase", HasPrefixedCamelCase(field.Name, "t_"), "t_" + IdentifierNames.ToCamelCase(field.Name)),
            { IsStatic: true } => ("static field", "s_camelCase", HasPrefixedCamelCase(field.Name, "s_"), "s_" + IdentifierNames.ToCamelCase(field.Name)),
            _ => ("field", "_camelCase", HasPrefixedCamelCase(field.Name, "_"), "_" + IdentifierNames.ToCamelCase(field.Name)),
        };

        if (!follows)
        {
            var access = field.DeclaredAccessibility switch
            {
                Accessibility.Internal => "Internal",
                Accessibility.ProtectedAndInternal => "Private protected",
                _ => "Private",
            };
            var label = field switch { { IsConst: true } => "常數", { IsStatic: true } => "static 欄位", _ => "欄位" };
            context.ReportDiagnostic(Diagnostic.Create(
                ReviewLensRules.PrivateFieldConvention, location, Rename(label, field.Name, suggested), field.Name, $"{access} {kind}", expected));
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
                var pascal = IdentifierNames.ToPascalCase(type.Name);
                var suggested = pascal.Length >= 2 && pascal[0] == 'I' && char.IsUpper(pascal[1]) ? pascal : "I" + pascal;
                context.ReportDiagnostic(Diagnostic.Create(
                    ReviewLensRules.InterfacePrefix, location, Rename("介面", type.Name, suggested), type.Name, suggested[1..]));
            }

            return;
        }

        if (!IsPascalCase(type.Name))
        {
            context.ReportDiagnostic(Diagnostic.Create(
                ReviewLensRules.TypePascalCase, location, Rename("型別", type.Name, IdentifierNames.ToPascalCase(type.Name)), type.Name));
        }
    }

    private static void AnalyzeMember(SymbolAnalysisContext context)
    {
        var symbol = context.Symbol;
        if (symbol.IsImplicitlyDeclared || symbol.IsOverride || SourceLocation(symbol) is not { } location)
        {
            return;
        }

        // 只檢查一般方法；建構子、運算子、屬性存取子、明確介面實作等名稱不是自己取的；
        // 頂層陳述式產生的 <Main>$ 等編譯器合成的名稱也不檢查。
        if (symbol is IMethodSymbol { MethodKind: not MethodKind.Ordinary } || IsExplicitImplementation(symbol) || !symbol.CanBeReferencedByName)
        {
            return;
        }

        // 測試方法：單元測試最佳做法（Follow test naming standards）以「受測方法_情境_預期行為」命名，底線是慣例。
        if (!IsPascalCase(symbol.Name) && !IsTestMethod(symbol))
        {
            var (kind, label) = symbol.Kind switch { SymbolKind.Property => ("Property", "屬性"), SymbolKind.Event => ("Event", "事件"), _ => ("Method", "方法") };
            context.ReportDiagnostic(Diagnostic.Create(
                ReviewLensRules.MemberPascalCase, location, Rename(label, symbol.Name, IdentifierNames.ToPascalCase(symbol.Name)), symbol.Name, kind));
        }

        if (symbol is IMethodSymbol method)
        {
            foreach (var parameter in method.Parameters)
            {
                if (parameter.Name != "_" && !IsCamelCase(parameter.Name) && SourceLocation(parameter) is { } parameterLocation)
                {
                    context.ReportDiagnostic(Diagnostic.Create(
                        ReviewLensRules.ParameterCamelCase, parameterLocation,
                        Rename("參數", parameter.Name, IdentifierNames.ToCamelCase(parameter.Name)), parameter.Name));
                }
            }
        }
    }

    /// <summary>由測試框架呼叫的方法（見 <see cref="TestMethods"/>）。</summary>
    private static bool IsTestMethod(ISymbol symbol) =>
        symbol.DeclaringSyntaxReferences.Select(r => r.GetSyntax())
            .OfType<Microsoft.CodeAnalysis.CSharp.Syntax.MethodDeclarationSyntax>().Any(TestMethods.IsTestMethod);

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

    /// <summary>
    /// 改名的修正方式由規則直接產生（新名稱是機械式轉換，模型常給錯，例如把 static 欄位改成 _camelCase）。
    /// 無法產生合法的新名稱時（例如轉換後變成關鍵字）回傳 null，改由模型撰寫建議。
    /// </summary>
    private static ImmutableDictionary<string, string?>? Rename(string kind, string name, string suggested) =>
        IdentifierNames.Validate(suggested, name) is { } valid
            ? ReviewLensRules.Suggest($"將{(char.IsAsciiLetter(kind[0]) ? " " : "")}{kind} '{name}' 改為 '{valid}'，並一併更新所有使用到的地方。")
            : null;
}
