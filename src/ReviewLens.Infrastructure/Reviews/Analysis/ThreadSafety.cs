using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ReviewLens.Infrastructure.Reviews.Analysis;

/// <summary>
/// 多執行緒共用狀態的語法訊號，用來決定是否送出執行緒相關的官方規範，以及告訴模型是哪幾行：
/// <list type="bullet">
/// <item>平行迴圈（Parallel.For／ForEach／ForEachAsync／Invoke、PLINQ 的 ForAll）的委派寫入外部的變數或欄位，
/// 或在外部的集合上呼叫 Add 等方法（平行程式設計的潛在問題：Avoid Writing to Shared Memory Locations、Avoid Calls to Non-Thread-Safe Methods）。</item>
/// <item>平行迴圈的委派呼叫 Console 等執行緒安全、但需要同步的 static 方法（Limit Calls to Thread-Safe Methods）。</item>
/// <item>在 lock 外修改 static 欄位（管理執行緒的最佳做法：Race conditions 的 objCt++、Avoid providing static methods that alter static state）。</item>
/// </list>
/// 只看語法，不判斷是否真的有競爭：以 lock 保護、Interlocked、System.Collections.Concurrent 的集合、
/// 平行迴圈中依索引寫入陣列（每個迭代寫入不同的位置）都不算；是否違反仍由模型依片段判斷。
/// </summary>
internal static class ThreadSafety
{
    private static readonly HashSet<string> ParallelMethods = new(StringComparer.Ordinal) { "For", "ForEach", "ForEachAsync", "Invoke" };

    /// <summary>會修改集合或物件狀態的常見方法（List、Dictionary、HashSet、Queue、Stack、Stream 等）。</summary>
    private static readonly HashSet<string> MutatingMethods = new(StringComparer.Ordinal)
    {
        "Add", "AddRange", "Insert", "Remove", "RemoveAt", "RemoveAll", "Clear", "Enqueue", "Dequeue", "Push", "Pop", "TryAdd", "Write", "WriteByte",
    };

    /// <summary>平行迴圈的委派中，寫入委派外部狀態的運算式。</summary>
    public static IReadOnlyList<SyntaxNode> SharedWritesInParallelLoops(SyntaxNode root)
    {
        var concurrent = ConcurrentNames(root);
        var arrays = ArrayNames(root);
        var writes = new List<SyntaxNode>();
        foreach (var body in ParallelLoopBodies(root))
        {
            var locals = body.DescendantNodesAndSelf()
                .Select(n => n switch
                {
                    ParameterSyntax p => p.Identifier.ValueText,
                    VariableDeclaratorSyntax v => v.Identifier.ValueText,
                    SingleVariableDesignationSyntax d => d.Identifier.ValueText,
                    ForEachStatementSyntax f => f.Identifier.ValueText,
                    _ => null,
                })
                .OfType<string>()
                .ToHashSet(StringComparer.Ordinal);
            bool IsShared(ExpressionSyntax target) =>
                RootName(target) is { } name && !locals.Contains(name) && !concurrent.Contains(name) &&
                !(target is ElementAccessExpressionSyntax && arrays.Contains(name));

            writes.AddRange(Mutations(body).Where(m => !IsLocked(m.Node, body) && IsShared(m.Target)).Select(m => m.Node));
        }

        return writes;
    }

    /// <summary>在 lock 外修改 static 欄位的運算式（static 建構函式、[ThreadStatic] 欄位、Concurrent 集合不算）。</summary>
    public static IReadOnlyList<(SyntaxNode Node, bool IsIncrement, bool InStaticMethod)> StaticFieldMutations(SyntaxNode root)
    {
        var concurrent = ConcurrentNames(root);
        var staticFields = root.DescendantNodes().OfType<FieldDeclarationSyntax>()
            .Where(f => f.Modifiers.Any(SyntaxKind.StaticKeyword) && !f.Modifiers.Any(SyntaxKind.ConstKeyword) &&
                        !f.AttributeLists.SelectMany(l => l.Attributes).Any(a => a.Name.ToString() is "ThreadStatic" or "ThreadStaticAttribute"))
            .SelectMany(f => f.Declaration.Variables.Select(v => v.Identifier.ValueText))
            .Where(name => !concurrent.Contains(name))
            .ToHashSet(StringComparer.Ordinal);
        if (staticFields.Count == 0)
        {
            return [];
        }

        return [.. Mutations(root)
            .Where(m => FieldName(m.Target) is { } name && staticFields.Contains(name))
            .Where(m => !m.Node.Ancestors().Any(a => a is LockStatementSyntax or FieldDeclarationSyntax ||
                                                     a is ConstructorDeclarationSyntax c && c.Modifiers.Any(SyntaxKind.StaticKeyword)))
            .Select(m => (m.Node, m.IsIncrement,
                InStaticMethod: m.Node.Ancestors().OfType<BaseMethodDeclarationSyntax>().FirstOrDefault()?.Modifiers.Any(SyntaxKind.StaticKeyword) == true))];
    }

    /// <summary>
    /// 平行迴圈的委派中呼叫 Console／Debug／Trace 的 Write 方法（Limit Calls to Thread-Safe Methods）：
    /// 這些 static 方法是執行緒安全的，但每次呼叫都要同步，平行化的效益會被抵銷。
    /// </summary>
    public static IReadOnlyList<InvocationExpressionSyntax> SynchronizedCallsInParallelLoops(SyntaxNode root) =>
        [.. ParallelLoopBodies(root)
            .SelectMany(body => body.DescendantNodes().OfType<InvocationExpressionSyntax>())
            .Where(i => i.Expression is MemberAccessExpressionSyntax member &&
                        member.Name.Identifier.ValueText.StartsWith("Write", StringComparison.Ordinal) &&
                        LastName(member.Expression) is "Console" or "Debug" or "Trace")];

    /// <summary>平行迴圈的委派主體：Parallel.For／ForEach／ForEachAsync／Invoke 與 PLINQ ForAll 的 lambda 或匿名方法。</summary>
    private static IEnumerable<SyntaxNode> ParallelLoopBodies(SyntaxNode root) =>
        root.DescendantNodes().OfType<InvocationExpressionSyntax>()
            .Where(i => i.Expression is MemberAccessExpressionSyntax member &&
                        ((ParallelMethods.Contains(member.Name.Identifier.ValueText) && RootName(member.Expression) == "Parallel") ||
                         member.Name.Identifier.ValueText == "ForAll"))
            .SelectMany(i => i.ArgumentList.Arguments.Select(a => a.Expression).OfType<AnonymousFunctionExpressionSyntax>())
            .Select(f => (SyntaxNode)f);

    /// <summary>修改狀態的運算式與被修改的對象：指派（含 +=、依索引寫入 rates[key] = ...）、++／--、在物件上呼叫 Add 等方法。</summary>
    private static IEnumerable<(SyntaxNode Node, ExpressionSyntax Target, bool IsIncrement)> Mutations(SyntaxNode scope)
    {
        foreach (var node in scope.DescendantNodes())
        {
            switch (node)
            {
                case AssignmentExpressionSyntax assignment:
                    yield return (assignment, assignment.Left, !assignment.IsKind(SyntaxKind.SimpleAssignmentExpression));
                    break;
                case PostfixUnaryExpressionSyntax { RawKind: (int)SyntaxKind.PostIncrementExpression or (int)SyntaxKind.PostDecrementExpression } postfix:
                    yield return (postfix, postfix.Operand, true);
                    break;
                case PrefixUnaryExpressionSyntax { RawKind: (int)SyntaxKind.PreIncrementExpression or (int)SyntaxKind.PreDecrementExpression } prefix:
                    yield return (prefix, prefix.Operand, true);
                    break;
                case InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax member } invocation
                    when MutatingMethods.Contains(member.Name.Identifier.ValueText) && RootName(member.Expression) is not ("Interlocked" or "Console"):
                    yield return (invocation, member.Expression, false);
                    break;
            }
        }
    }

    private static bool IsLocked(SyntaxNode node, SyntaxNode body) =>
        node.Ancestors().TakeWhile(a => a != body).Any(a => a is LockStatementSyntax);

    /// <summary>以 System.Collections.Concurrent 型別宣告或建立的欄位與變數名稱（例如 ConcurrentBag、ConcurrentDictionary、BlockingCollection）。</summary>
    private static HashSet<string> ConcurrentNames(SyntaxNode root) =>
        root.DescendantNodes().OfType<VariableDeclaratorSyntax>()
            .Where(v => v.Parent is VariableDeclarationSyntax declaration &&
                        (IsConcurrentType(declaration.Type) ||
                         v.Initializer?.Value is ObjectCreationExpressionSyntax { Type: var created } && IsConcurrentType(created)))
            .Select(v => v.Identifier.ValueText)
            .Concat(root.DescendantNodes().OfType<ParameterSyntax>().Where(p => p.Type is not null && IsConcurrentType(p.Type)).Select(p => p.Identifier.ValueText))
            .ToHashSet(StringComparer.Ordinal);

    private static bool IsConcurrentType(TypeSyntax type)
    {
        var name = type switch
        {
            GenericNameSyntax g => g.Identifier.ValueText,
            QualifiedNameSyntax { Right: var right } => right.Identifier.ValueText,
            IdentifierNameSyntax i => i.Identifier.ValueText,
            _ => string.Empty,
        };
        return name.StartsWith("Concurrent", StringComparison.Ordinal) || name == "BlockingCollection";
    }

    /// <summary>宣告為陣列（int[]）或以陣列建立（new int[n]）的欄位與變數名稱。</summary>
    private static HashSet<string> ArrayNames(SyntaxNode root) =>
        root.DescendantNodes().OfType<VariableDeclaratorSyntax>()
            .Where(v => v.Parent is VariableDeclarationSyntax { Type: ArrayTypeSyntax } ||
                        v.Initializer?.Value is ArrayCreationExpressionSyntax or ImplicitArrayCreationExpressionSyntax)
            .Select(v => v.Identifier.ValueText)
            .Concat(root.DescendantNodes().OfType<ParameterSyntax>().Where(p => p.Type is ArrayTypeSyntax).Select(p => p.Identifier.ValueText))
            .ToHashSet(StringComparer.Ordinal);

    /// <summary>運算式最右邊的名稱：Console → Console、System.Console → Console。</summary>
    private static string? LastName(ExpressionSyntax expression) => expression switch
    {
        IdentifierNameSyntax i => i.Identifier.ValueText,
        MemberAccessExpressionSyntax m => m.Name.Identifier.ValueText,
        _ => null,
    };

    /// <summary>運算式最左邊的名稱：total、_items.Count → _items、this._items → _items、Counter.s_count → Counter。</summary>
    private static string? RootName(ExpressionSyntax expression) => expression switch
    {
        IdentifierNameSyntax i => i.Identifier.ValueText,
        MemberAccessExpressionSyntax { Expression: ThisExpressionSyntax, Name: var name } => name.Identifier.ValueText,
        MemberAccessExpressionSyntax m => RootName(m.Expression),
        ElementAccessExpressionSyntax e => RootName(e.Expression),
        ParenthesizedExpressionSyntax p => RootName(p.Expression),
        _ => null,
    };

    /// <summary>被修改的欄位名稱：_count、this._count、Counter._count、s_items（呼叫 s_items.Add）、s_rates（寫入 s_rates[key]）。</summary>
    private static string? FieldName(ExpressionSyntax target) => target switch
    {
        IdentifierNameSyntax i => i.Identifier.ValueText,
        ElementAccessExpressionSyntax e => FieldName(e.Expression),
        MemberAccessExpressionSyntax { Expression: ThisExpressionSyntax or IdentifierNameSyntax, Name: var name } m
            when m.Expression is ThisExpressionSyntax || char.IsUpper(((IdentifierNameSyntax)m.Expression).Identifier.ValueText[0]) => name.Identifier.ValueText,
        _ => null,
    };
}
