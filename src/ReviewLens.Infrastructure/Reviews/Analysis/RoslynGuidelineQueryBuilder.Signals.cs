using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ReviewLens.Infrastructure.Reviews.Analysis;

/// <summary>
/// EF Core 查詢、DI、middleware、非同步與型別名稱的語法訊號。和其他訊號一樣只看語法、只決定要不要送出那條規範，
/// 是否違反仍由模型依片段判斷。
/// </summary>
public sealed partial class RoslynGuidelineQueryBuilder
{
    public const string ColumnExpressionFilters = "If a query filters by an expression over a column (e.g. price / 2), a simple index cannot be used";
    public const string KeysetPagination = "Use keyset pagination instead of offset pagination: Skip and Take still require the database to process the skipped rows";
    public const string ServiceDisposal = "The container is responsible for cleanup of types it creates and calls Dispose on IDisposable instances; services resolved from the container should never be disposed by the developer";
    public const string MiddlewareScopedServices = "Scoped lifetime services used by middleware constructors aren't shared with other dependency-injected types during each request; add these services to the InvokeAsync method's signature";
    public const string SynchronizedCallsInParallel = "Limit calls to thread-safe methods: most static methods in .NET are thread-safe, but the synchronization involved can lead to significant slowdown";
    public const string WaitForMultipleTasks = "Use Task.WhenAll to perform a nonblocking wait on multiple tasks instead of awaiting each task in a loop";
    public const string CoreTypeNameConflicts = "DO NOT give types names that would conflict with any type in the Core namespaces, for example never use Stream as a type name";

    private static readonly HashSet<SyntaxKind> ComparisonKinds =
    [
        SyntaxKind.LessThanExpression, SyntaxKind.LessThanOrEqualExpression, SyntaxKind.GreaterThanExpression,
        SyntaxKind.GreaterThanOrEqualExpression, SyntaxKind.EqualsExpression, SyntaxKind.NotEqualsExpression,
    ];

    private static readonly HashSet<SyntaxKind> ArithmeticKinds =
    [
        SyntaxKind.AddExpression, SyntaxKind.SubtractExpression, SyntaxKind.MultiplyExpression, SyntaxKind.DivideExpression, SyntaxKind.ModuloExpression,
    ];

    /// <summary>集合導覽屬性上的 LINQ 運算（<c>o.Lines.Count()</c>）是子查詢，不是對欄位做運算。</summary>
    private static readonly HashSet<string> SubqueryOperators = new(StringComparer.Ordinal)
    {
        "Count", "LongCount", "Any", "All", "Sum", "Min", "Max", "Average", "Contains", "Where", "Select", "First", "FirstOrDefault",
    };

    /// <summary>通常註冊為 singleton、在 middleware 建構函式注入也沒有問題的框架服務。</summary>
    private static readonly HashSet<string> SingletonFrameworkServices = new(StringComparer.Ordinal)
    {
        "ILogger", "ILoggerFactory", "IOptions", "IOptionsMonitor", "IConfiguration", "IWebHostEnvironment", "IHostEnvironment",
        "IHostApplicationLifetime", "TimeProvider",
    };

    /// <summary>
    /// Core 命名空間（System、System.IO、System.Collections.Generic、System.Threading、System.Threading.Tasks、System.Text）中最常用的型別名稱。
    /// 只列衝突明顯的型別；Range、Index、Timer 等在領域模型中也常見、或本身就有多個同名型別的名稱不列入。
    /// </summary>
    private static readonly HashSet<string> CoreTypeNames = new(StringComparer.Ordinal)
    {
        "Task", "ValueTask", "Thread", "Parallel", "Monitor", "Mutex", "Semaphore", "Interlocked", "Stream", "File", "Directory", "Path",
        "Console", "Action", "Func", "Buffer", "Convert", "Math", "Random", "Encoding", "Exception", "Attribute", "Type", "Object", "String",
        "Array", "Enum", "Tuple", "Version", "Uri", "Guid", "DateTime", "TimeSpan", "Environment", "Delegate", "EventHandler", "Activator",
        "Lazy", "Nullable", "List", "Dictionary", "HashSet", "Queue", "Stack",
    };

    /// <summary>
    /// Where 的條件對欄位做運算後再比較（<c>s.StartedAt.AddDays(30) &lt; now</c>、<c>p.Price / 2 &gt; limit</c>）：資料庫無法使用欄位上的索引。
    /// 比較的一側是以 lambda 參數開頭的方法呼叫或算術運算才算；運算放在另一側的值上（<c>s.StartedAt &lt; now.AddDays(-30)</c>）不算。
    /// </summary>
    private static bool FiltersOnColumnExpression(IReadOnlyList<SyntaxNode> nodes) => ColumnExpressionComparisons(nodes).Any();

    /// <summary>Where 條件中，一側對欄位做運算的比較式（見 <see cref="FiltersOnColumnExpression"/>）。</summary>
    private static IEnumerable<BinaryExpressionSyntax> ColumnExpressionComparisons(IReadOnlyList<SyntaxNode> nodes) =>
        nodes.OfType<InvocationExpressionSyntax>()
            .Where(i => i.Expression is MemberAccessExpressionSyntax { Name.Identifier.ValueText: "Where" })
            .SelectMany(i => i.ArgumentList.Arguments.Select(a => a.Expression).OfType<SimpleLambdaExpressionSyntax>())
            .SelectMany(lambda => lambda.Body.DescendantNodesAndSelf().OfType<BinaryExpressionSyntax>()
                .Where(b => ComparisonKinds.Contains(b.Kind()))
                .Where(b => IsColumnExpression(b.Left, lambda.Parameter.Identifier.ValueText) ||
                            IsColumnExpression(b.Right, lambda.Parameter.Identifier.ValueText)));

    private static bool IsColumnExpression(ExpressionSyntax side, string parameter)
    {
        bool StartsWithParameter(ExpressionSyntax e) => e switch
        {
            IdentifierNameSyntax id => id.Identifier.ValueText == parameter,
            MemberAccessExpressionSyntax m => StartsWithParameter(m.Expression),
            InvocationExpressionSyntax inv => StartsWithParameter(inv.Expression),
            ParenthesizedExpressionSyntax p => StartsWithParameter(p.Expression),
            _ => false,
        };

        return side switch
        {
            ParenthesizedExpressionSyntax p => IsColumnExpression(p.Expression, parameter),
            InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax member } =>
                member.Expression is MemberAccessExpressionSyntax && StartsWithParameter(member.Expression) &&
                !SubqueryOperators.Contains(member.Name.Identifier.ValueText),
            BinaryExpressionSyntax b when ArithmeticKinds.Contains(b.Kind()) => StartsWithParameter(b.Left) || StartsWithParameter(b.Right),
            _ => false,
        };
    }

    /// <summary>同一個查詢以 Skip 跳過前面的資料列再 Take（offset 分頁）。</summary>
    private static bool UsesOffsetPagination(IReadOnlyList<SyntaxNode> nodes) =>
        nodes.OfType<InvocationExpressionSyntax>()
            .Where(i => i.Expression is MemberAccessExpressionSyntax { Name.Identifier.ValueText: "Take" })
            .Any(take => take.DescendantNodes().OfType<MemberAccessExpressionSyntax>().Any(m => m.Name.Identifier.ValueText == "Skip"));

    /// <summary>
    /// 對建構函式注入的物件（建構函式參數，或由參數指派的欄位）呼叫 Dispose／DisposeAsync：由容器解析的服務應由容器處置。
    /// 在型別自己的 Dispose／DisposeAsync 中處置（取得所有權的包裝類別）不算。
    /// </summary>
    private static bool DisposesInjectedService(IReadOnlyList<TypeDeclarationSyntax> types) =>
        types.Any(type =>
        {
            var injected = InjectedNames(type);
            return injected.Count > 0 && type.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(i =>
                i.Expression is MemberAccessExpressionSyntax { Name.Identifier.ValueText: "Dispose" or "DisposeAsync" } member &&
                member.Expression switch
                {
                    IdentifierNameSyntax id => injected.Contains(id.Identifier.ValueText),
                    MemberAccessExpressionSyntax { Expression: ThisExpressionSyntax, Name: var name } => injected.Contains(name.Identifier.ValueText),
                    _ => false,
                } &&
                i.Ancestors().OfType<MethodDeclarationSyntax>().FirstOrDefault()?.Identifier.ValueText is not ("Dispose" or "DisposeAsync"));
        });

    /// <summary>主要建構函式與建構函式的參數名稱，以及在建構函式中由參數指派的欄位名稱。</summary>
    private static HashSet<string> InjectedNames(TypeDeclarationSyntax type)
    {
        var constructors = type.Members.OfType<ConstructorDeclarationSyntax>().Where(c => !c.Modifiers.Any(SyntaxKind.StaticKeyword)).ToList();
        var parameters = (type.ParameterList?.Parameters ?? [])
            .Concat(constructors.SelectMany(c => c.ParameterList.Parameters))
            .Select(p => p.Identifier.ValueText)
            .ToHashSet(StringComparer.Ordinal);
        var fields = constructors
            .SelectMany(c => c.DescendantNodes().OfType<AssignmentExpressionSyntax>())
            .Where(a => a.Right is IdentifierNameSyntax right && parameters.Contains(right.Identifier.ValueText))
            .Select(a => a.Left switch
            {
                IdentifierNameSyntax id => id.Identifier.ValueText,
                MemberAccessExpressionSyntax { Expression: ThisExpressionSyntax, Name: var name } => name.Identifier.ValueText,
                _ => null,
            })
            .OfType<string>();
        parameters.UnionWith(fields);
        return parameters;
    }

    /// <summary>
    /// 慣例式 middleware（建構函式有 RequestDelegate 參數，且有 Invoke／InvokeAsync 方法）的建構函式還注入了其他服務：
    /// middleware 只在啟動時建立一次，scoped 服務應改由 InvokeAsync 的參數注入。ILogger、IOptions 等通常是 singleton 的框架服務不算。
    /// </summary>
    private static bool InjectsServicesIntoMiddlewareConstructor(IReadOnlyList<TypeDeclarationSyntax> types) =>
        types.Any(type =>
        {
            var parameterLists = type.Members.OfType<ConstructorDeclarationSyntax>().Select(c => c.ParameterList)
                .Prepend(type.ParameterList).OfType<ParameterListSyntax>();
            return type.Members.OfType<MethodDeclarationSyntax>().Any(m => m.Identifier.ValueText is "Invoke" or "InvokeAsync") &&
                   parameterLists.Any(list =>
                       list.Parameters.Any(p => p.Type is { } t && SimpleName(t) == "RequestDelegate") &&
                       list.Parameters.Any(p => p.Type is { } t && SimpleName(t) != "RequestDelegate" && !SingletonFrameworkServices.Contains(SimpleName(t))));
        });

    /// <summary>
    /// 迴圈中逐一 await 以迴圈變數呼叫的非同步方法，並使用它的結果（<c>users.Add(await client.GetUserAsync(id))</c>）：
    /// 互不相依的工作可以同時開始，再以 Task.WhenAll 等待。只 await、不使用結果的呼叫（依序寫入等）不算。
    /// </summary>
    private static bool AwaitsEachItemInLoop(IReadOnlyList<SyntaxNode> nodes) => AwaitedPerItemCalls(nodes).Any();

    /// <summary>迴圈中逐一 await、以迴圈變數呼叫且使用結果的非同步呼叫（見 <see cref="AwaitsEachItemInLoop"/>），連同所在的迴圈與迴圈變數。</summary>
    private static IEnumerable<(StatementSyntax Loop, string Variable, AwaitExpressionSyntax Await)> AwaitedPerItemCalls(IReadOnlyList<SyntaxNode> nodes) =>
        nodes.OfType<StatementSyntax>()
            .Select(loop => loop switch
            {
                ForEachStatementSyntax { AwaitKeyword.RawKind: 0 } f => (Loop: loop, Variable: f.Identifier.ValueText, Body: f.Statement),
                ForStatementSyntax { Declaration.Variables: [var v] } f => (Loop: loop, Variable: v.Identifier.ValueText, Body: f.Statement),
                _ => (Loop: loop, Variable: (string?)null, Body: (StatementSyntax?)null),
            })
            .Where(l => l.Variable is not null)
            .SelectMany(l => l.Body!.DescendantNodes().OfType<AwaitExpressionSyntax>()
                .Where(a => a.Parent is not ExpressionStatementSyntax &&
                            a.Expression.DescendantNodesAndSelf().OfType<ArgumentSyntax>()
                                .Any(arg => arg.DescendantNodesAndSelf().OfType<IdentifierNameSyntax>().Any(id => id.Identifier.ValueText == l.Variable)))
                .Select(a => (l.Loop, l.Variable!, a)));

    /// <summary>
    /// 「Use indexes properly」指出 Where 條件中對欄位做運算後再比較的行；「Wait for multiple tasks to complete」指出迴圈中逐一 await 的呼叫。
    /// 和其他重點說明一樣只陳述程式碼的結構，是否違反仍由模型依片段判斷。
    /// </summary>
    private static string? SignalFocus(string code, string heading)
    {
        var indexes = heading.Contains("Use indexes properly", StringComparison.OrdinalIgnoreCase);
        var multipleTasks = heading.Contains("Wait for multiple tasks", StringComparison.OrdinalIgnoreCase);
        if (!indexes && !multipleTasks)
        {
            return null;
        }

        var tree = CSharpSyntaxTree.ParseText(code, ParseOptions);
        var nodes = tree.GetRoot().DescendantNodes().ToList();
        int Line(SyntaxNode node) => tree.GetLineSpan(node.Span).StartLinePosition.Line + 1;

        if (indexes)
        {
            if (!UsesEfCore(nodes))
            {
                return null;
            }

            var filters = ColumnExpressionComparisons(nodes)
                .Select(b => $"line {Line(b)} (`{b}`)")
                .Distinct(StringComparer.Ordinal)
                .ToList();
            return filters.Count == 0
                ? null
                : $"This excerpt was selected because a query filter compares the result of an expression over a column instead of the column itself: {string.Join("; ", filters)}. " +
                  "Check those statements against this excerpt.";
        }

        if (LoadsRelatedDataInLoop(nodes))
        {
            return null;
        }

        var calls = AwaitedPerItemCalls(nodes)
            .Select(c =>
            {
                var span = tree.GetLineSpan(c.Loop.Span);
                var loop = c.Loop is ForEachStatementSyntax f ? $"the loop over `{f.Expression}`" : "the loop";
                return $"line {Line(c.Await)} (`{c.Await}` in {loop}, lines {span.StartLinePosition.Line + 1}-{span.EndLinePosition.Line + 1})";
            })
            .Distinct(StringComparer.Ordinal)
            .ToList();
        return calls.Count == 0
            ? null
            : "This excerpt was selected because the code awaits an asynchronous call for each item of a loop and uses its result, " +
              $"so each call starts only after the previous one has finished: {string.Join("; ", calls)}. Check those statements against this excerpt.";
    }

    /// <summary>宣告的型別與 Core 命名空間的常用型別同名（例如待辦事項命名為 Task）。</summary>
    private static bool DeclaresCoreTypeName(IReadOnlyList<SyntaxNode> nodes) =>
        nodes.OfType<BaseTypeDeclarationSyntax>().Any(t => CoreTypeNames.Contains(t.Identifier.ValueText)) ||
        nodes.OfType<DelegateDeclarationSyntax>().Any(d => CoreTypeNames.Contains(d.Identifier.ValueText));
}
