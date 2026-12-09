using System.Collections.Immutable;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace ReviewLens.Infrastructure.Reviews.Analysis;

/// <summary>
/// RL2001～RL2008、RL2011：C# 程式碼慣例的「Language guidelines」。只處理可以由語法與型別確定判斷的條目；
/// 判斷條件依文件的描述（例如「型別明顯」只認 <c>new</c>、明確轉型與常值），不明確的情況寧可不回報。
/// 修正方式是機械式的，因此由規則直接產生（<see cref="ReviewLensRules.Suggest"/>），不交給 LLM。
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class LanguageGuidelinesAnalyzer : DiagnosticAnalyzer
{
    /// <summary>有語言關鍵字的型別。不含 IntPtr／UIntPtr：在 Interop 程式碼中常當成控制代碼使用，改寫成 nint 反而不清楚。</summary>
    private static readonly ImmutableDictionary<SpecialType, string> Keywords = new Dictionary<SpecialType, string>
    {
        [SpecialType.System_Object] = "object",
        [SpecialType.System_Boolean] = "bool",
        [SpecialType.System_Char] = "char",
        [SpecialType.System_SByte] = "sbyte",
        [SpecialType.System_Byte] = "byte",
        [SpecialType.System_Int16] = "short",
        [SpecialType.System_UInt16] = "ushort",
        [SpecialType.System_Int32] = "int",
        [SpecialType.System_UInt32] = "uint",
        [SpecialType.System_Int64] = "long",
        [SpecialType.System_UInt64] = "ulong",
        [SpecialType.System_Decimal] = "decimal",
        [SpecialType.System_Single] = "float",
        [SpecialType.System_Double] = "double",
        [SpecialType.System_String] = "string",
    }.ToImmutableDictionary();

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
        [
            ReviewLensRules.LanguageKeyword, ReviewLensRules.UnsignedType, ReviewLensRules.VarTypeNotApparent,
            ReviewLensRules.VarInForeach, ReviewLensRules.ConditionalLogicalOperator, ReviewLensRules.UsingInsteadOfTryFinally,
            ReviewLensRules.StringInterpolation, ReviewLensRules.StringBuilderInLoop, ReviewLensRules.FuncAndActionDelegates,
        ];

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterSyntaxNodeAction(AnalyzeRuntimeTypeName, SyntaxKind.IdentifierName);
        context.RegisterSyntaxNodeAction(AnalyzeUnsignedType, SyntaxKind.PredefinedType);
        context.RegisterSyntaxNodeAction(AnalyzeVarDeclaration, SyntaxKind.LocalDeclarationStatement);
        context.RegisterSyntaxNodeAction(AnalyzeForeach, SyntaxKind.ForEachStatement);
        context.RegisterSyntaxNodeAction(AnalyzeLogicalOperator, SyntaxKind.BitwiseAndExpression, SyntaxKind.BitwiseOrExpression);
        context.RegisterSyntaxNodeAction(AnalyzeTryFinally, SyntaxKind.TryStatement);
        context.RegisterSyntaxNodeAction(AnalyzeStringConcatenation, SyntaxKind.AddExpression);
        context.RegisterSyntaxNodeAction(AnalyzeStringAppend, SyntaxKind.AddAssignmentExpression, SyntaxKind.SimpleAssignmentExpression);
        context.RegisterSyntaxNodeAction(AnalyzeDelegate, SyntaxKind.DelegateDeclaration);
    }

    /// <summary>RL2001：使用 <c>int</c>、<c>string</c> 等語言關鍵字，而不是 <c>Int32</c>、<c>System.String</c>。</summary>
    private static void AnalyzeRuntimeTypeName(SyntaxNodeAnalysisContext context)
    {
        var name = (IdentifierNameSyntax)context.Node;
        if (!Keywords.Keys.Any(t => name.Identifier.ValueText == RuntimeName(t)) ||
            name.IsVar || name.Ancestors().Any(a => a is UsingDirectiveSyntax or DocumentationCommentTriviaSyntax) ||
            context.SemanticModel.GetSymbolInfo(name, context.CancellationToken).Symbol is not INamedTypeSymbol type ||
            !Keywords.TryGetValue(type.SpecialType, out var keyword))
        {
            return;
        }

        // System.Int32、global::System.Int32 回報整個名稱；nameof(Int32) 取的是名稱本身，不回報。
        SyntaxNode target = name.Parent switch
        {
            QualifiedNameSyntax q when q.Right == name => q,
            MemberAccessExpressionSyntax m when m.Name == name => m,
            _ => name,
        };

        if (target.Parent is ArgumentSyntax { Parent.Parent: InvocationExpressionSyntax { Expression: IdentifierNameSyntax { Identifier.ValueText: "nameof" } } })
        {
            return;
        }

        context.ReportDiagnostic(Diagnostic.Create(
            ReviewLensRules.LanguageKeyword, target.GetLocation(),
            ReviewLensRules.Suggest($"將 '{target}' 改為語言關鍵字 '{keyword}'。"), keyword, target.ToString()));
    }

    private static string RuntimeName(SpecialType type) => type.ToString()["System_".Length..];

    /// <summary>
    /// RL2002：宣告使用 <c>uint</c>、<c>ulong</c>、<c>ushort</c>。只檢查宣告（欄位、屬性、方法、參數、區域變數）；
    /// 覆寫、介面實作、extern 方法與 StructLayout 型別的簽章由外部決定，不回報。
    /// </summary>
    private static void AnalyzeUnsignedType(SyntaxNodeAnalysisContext context)
    {
        var predefined = (PredefinedTypeSyntax)context.Node;
        if (!predefined.Keyword.IsKind(SyntaxKind.UIntKeyword) && !predefined.Keyword.IsKind(SyntaxKind.ULongKeyword) &&
            !predefined.Keyword.IsKind(SyntaxKind.UShortKeyword))
        {
            return;
        }

        // uint?、uint[] 視為同一個宣告型別。
        SyntaxNode typeNode = predefined;
        while (typeNode.Parent is NullableTypeSyntax or ArrayTypeSyntax)
        {
            typeNode = typeNode.Parent;
        }

        var isDeclarationType = typeNode.Parent switch
        {
            VariableDeclarationSyntax v => v.Type == typeNode && v.Parent is FieldDeclarationSyntax or LocalDeclarationStatementSyntax,
            PropertyDeclarationSyntax p => p.Type == typeNode,
            MethodDeclarationSyntax m => m.ReturnType == typeNode,
            ParameterSyntax { Parent: ParameterListSyntax { Parent: MethodDeclarationSyntax or ConstructorDeclarationSyntax } } p => p.Type == typeNode,
            _ => false,
        };

        if (!isDeclarationType || IsSignatureFixedExternally(context, typeNode))
        {
            return;
        }

        var replacement = typeNode.ToString().Replace(predefined.Keyword.Text, predefined.Keyword.IsKind(SyntaxKind.UShortKeyword) ? "int" : predefined.Keyword.IsKind(SyntaxKind.ULongKeyword) ? "long" : "int", StringComparison.Ordinal);
        context.ReportDiagnostic(Diagnostic.Create(
            ReviewLensRules.UnsignedType, typeNode.GetLocation(),
            ReviewLensRules.Suggest($"將 '{typeNode}' 改為 '{replacement}'；只有這個值本身就是無號資料（例如與外部系統的格式對應）時才保留無號型別。"),
            typeNode.ToString()));
    }

    private static bool IsSignatureFixedExternally(SyntaxNodeAnalysisContext context, SyntaxNode typeNode)
    {
        var member = typeNode.FirstAncestorOrSelf<MemberDeclarationSyntax>();
        if (member is null)
        {
            return false;
        }

        var symbol = member switch
        {
            FieldDeclarationSyntax f => f.Declaration.Variables.Count > 0 ? context.SemanticModel.GetDeclaredSymbol(f.Declaration.Variables[0], context.CancellationToken) : null,
            _ => context.SemanticModel.GetDeclaredSymbol(member, context.CancellationToken),
        };

        if (symbol is null)
        {
            return false;
        }

        // 區域變數不受外部簽章限制。
        if (typeNode.FirstAncestorOrSelf<LocalDeclarationStatementSyntax>() is not null)
        {
            return false;
        }

        if (symbol.IsOverride || symbol.IsExtern || IsInterfaceImplementation(symbol) ||
            symbol.ContainingType?.GetAttributes().Any(a => a.AttributeClass?.Name == "StructLayoutAttribute") == true)
        {
            return true;
        }

        return symbol.GetAttributes().Any(a => a.AttributeClass?.Name is "DllImportAttribute" or "LibraryImportAttribute");
    }

    private static bool IsInterfaceImplementation(ISymbol symbol)
    {
        if (symbol.ContainingType is not { } type)
        {
            return false;
        }

        return symbol switch
        {
            IMethodSymbol { ExplicitInterfaceImplementations.Length: > 0 } or IPropertySymbol { ExplicitInterfaceImplementations.Length: > 0 } => true,
            _ => type.AllInterfaces.SelectMany(i => i.GetMembers())
                .Any(m => SymbolEqualityComparer.Default.Equals(type.FindImplementationForInterfaceMember(m), symbol)),
        };
    }

    /// <summary>
    /// RL2003：型別無法從指派的右側看出時不使用 <c>var</c>。依文件，<c>new</c>、明確轉型與常值才算型別明顯；
    /// 匿名型別、LINQ 查詢結果（文件建議用 var）與無法解析的型別不回報。<c>for</c> 迴圈的變數不在這裡（文件建議用 var）。
    /// </summary>
    private static void AnalyzeVarDeclaration(SyntaxNodeAnalysisContext context)
    {
        var statement = (LocalDeclarationStatementSyntax)context.Node;
        var declaration = statement.Declaration;
        if (!declaration.Type.IsVar || !IsImplicitVar(context, declaration.Type))
        {
            return;
        }

        foreach (var variable in declaration.Variables)
        {
            if (variable.Initializer?.Value is not { } value || IsTypeApparent(context, value))
            {
                continue;
            }

            if (context.SemanticModel.GetDeclaredSymbol(variable, context.CancellationToken) is ILocalSymbol { Type: var type } && IsReportableType(type))
            {
                var flowState = context.SemanticModel.GetTypeInfo(value, context.CancellationToken).Nullability.FlowState;
                var typeName = ExplicitType(type, flowState == NullableFlowState.MaybeNull).ToMinimalDisplayString(context.SemanticModel, variable.SpanStart);
                context.ReportDiagnostic(Diagnostic.Create(
                    ReviewLensRules.VarTypeNotApparent, variable.GetLocation(),
                    ReviewLensRules.Suggest($"將 'var' 改為明確型別，例如：{typeName} {variable.Identifier.ValueText} = ...;"),
                    variable.Identifier.ValueText, typeName));
            }
        }
    }

    /// <summary>RL2004：<c>foreach</c> 的迴圈變數不使用 <c>var</c>（集合的元素型別通常看不出來）。</summary>
    private static void AnalyzeForeach(SyntaxNodeAnalysisContext context)
    {
        var loop = (ForEachStatementSyntax)context.Node;
        if (!loop.Type.IsVar || !IsImplicitVar(context, loop.Type) ||
            context.SemanticModel.GetDeclaredSymbol(loop, context.CancellationToken) is not ILocalSymbol { Type: var type } ||
            !IsReportableType(type))
        {
            return;
        }

        var location = Location.Create(loop.SyntaxTree, Microsoft.CodeAnalysis.Text.TextSpan.FromBounds(loop.Type.SpanStart, loop.Identifier.Span.End));
        var elementType = context.SemanticModel.GetForEachStatementInfo(loop).ElementType;
        var typeName = ExplicitType(type, elementType?.NullableAnnotation == NullableAnnotation.Annotated).ToMinimalDisplayString(context.SemanticModel, loop.SpanStart);
        context.ReportDiagnostic(Diagnostic.Create(
            ReviewLensRules.VarInForeach, location,
            ReviewLensRules.Suggest($"將 'var' 改為元素型別，例如：foreach ({typeName} {loop.Identifier.ValueText} in {loop.Expression})"),
            loop.Identifier.ValueText, typeName));
    }

    /// <summary>
    /// 建議的明確型別。開啟 Nullable 時 var 宣告的參考型別一律是可為 null（string?），
    /// 只有右側可能是 null（或元素型別本身可為 null）時才保留 ?，否則建議 string 而不是 string?。
    /// </summary>
    private static ITypeSymbol ExplicitType(ITypeSymbol type, bool maybeNull) =>
        type.IsReferenceType && type.NullableAnnotation == NullableAnnotation.Annotated && !maybeNull
            ? type.WithNullableAnnotation(NullableAnnotation.NotAnnotated)
            : type;

    /// <summary>排除名稱剛好是 var 的自訂型別。</summary>
    private static bool IsImplicitVar(SyntaxNodeAnalysisContext context, TypeSyntax type) =>
        context.SemanticModel.GetSymbolInfo(type, context.CancellationToken).Symbol is not INamedTypeSymbol { Name: "var" };

    private static bool IsReportableType(ITypeSymbol type) =>
        type.TypeKind != TypeKind.Error && !type.IsAnonymousType && !ContainsAnonymousOrErrorType(type);

    private static bool ContainsAnonymousOrErrorType(ITypeSymbol type) => type switch
    {
        INamedTypeSymbol named => named.TypeArguments.Any(t => t.IsAnonymousType || t.TypeKind == TypeKind.Error || ContainsAnonymousOrErrorType(t)),
        IArrayTypeSymbol array => array.ElementType.IsAnonymousType || ContainsAnonymousOrErrorType(array.ElementType),
        _ => false,
    };

    private static bool IsTypeApparent(SyntaxNodeAnalysisContext context, ExpressionSyntax value)
    {
        while (value is ParenthesizedExpressionSyntax parenthesized)
        {
            value = parenthesized.Expression;
        }

        return value switch
        {
            ObjectCreationExpressionSyntax or ArrayCreationExpressionSyntax or ImplicitArrayCreationExpressionSyntax or
                AnonymousObjectCreationExpressionSyntax or CastExpressionSyntax or LiteralExpressionSyntax or
                InterpolatedStringExpressionSyntax or DefaultExpressionSyntax or QueryExpressionSyntax => true,
            BinaryExpressionSyntax { RawKind: (int)SyntaxKind.AsExpression } => true,
            PrefixUnaryExpressionSyntax { Operand: LiteralExpressionSyntax } => true,
            _ => IsLinqCall(context, value),
        };
    }

    /// <summary>文件建議 LINQ 查詢的結果序列使用 var（常為巢狀泛型或匿名型別）。</summary>
    private static bool IsLinqCall(SyntaxNodeAnalysisContext context, ExpressionSyntax value) =>
        value is InvocationExpressionSyntax &&
        context.SemanticModel.GetSymbolInfo(value, context.CancellationToken).Symbol is IMethodSymbol method &&
        method.ContainingType is { Name: "Enumerable" or "Queryable", ContainingNamespace: { Name: "Linq", ContainingNamespace.Name: "System" } } &&
        method.ReturnType is INamedTypeSymbol { IsGenericType: true };

    /// <summary>RL2005：比較時用 <c>&amp;&amp;</c>、<c>||</c>。只回報兩邊都是 bool、且至少一邊是比較運算的 <c>&amp;</c>、<c>|</c>。</summary>
    private static void AnalyzeLogicalOperator(SyntaxNodeAnalysisContext context)
    {
        var binary = (BinaryExpressionSyntax)context.Node;
        if (!IsBoolean(context, binary.Left) || !IsBoolean(context, binary.Right) ||
            !(IsComparison(binary.Left) || IsComparison(binary.Right)))
        {
            return;
        }

        var (preferred, actual) = binary.IsKind(SyntaxKind.BitwiseAndExpression) ? ("&&", "&") : ("||", "|");
        context.ReportDiagnostic(Diagnostic.Create(
            ReviewLensRules.ConditionalLogicalOperator, binary.OperatorToken.GetLocation(),
            ReviewLensRules.Suggest($"將 '{actual}' 改為 '{preferred}'，例如：{binary.Left} {preferred} {binary.Right}（第一個條件已決定結果時，就不會執行第二個條件）。"),
            preferred, actual));
    }

    private static bool IsBoolean(SyntaxNodeAnalysisContext context, ExpressionSyntax expression) =>
        context.SemanticModel.GetTypeInfo(expression, context.CancellationToken).Type?.SpecialType == SpecialType.System_Boolean;

    private static bool IsComparison(ExpressionSyntax expression)
    {
        while (expression is ParenthesizedExpressionSyntax parenthesized)
        {
            expression = parenthesized.Expression;
        }

        return expression.Kind() is SyntaxKind.EqualsExpression or SyntaxKind.NotEqualsExpression or SyntaxKind.LessThanExpression or
            SyntaxKind.LessThanOrEqualExpression or SyntaxKind.GreaterThanExpression or SyntaxKind.GreaterThanOrEqualExpression or
            SyntaxKind.IsExpression or SyntaxKind.IsPatternExpression;
    }

    /// <summary>
    /// RL2006：<c>try-finally</c> 的 <c>finally</c> 只呼叫區域變數的 <c>Dispose</c> 時，改用 <c>using</c>。
    /// 有 <c>catch</c> 的 try 陳述式不回報（using 無法取代 catch）。
    /// </summary>
    private static void AnalyzeTryFinally(SyntaxNodeAnalysisContext context)
    {
        var statement = (TryStatementSyntax)context.Node;
        if (statement.Catches.Count > 0 || statement.Finally?.Block.Statements is not [var only])
        {
            return;
        }

        // 也接受 if (x != null) x.Dispose(); 的寫法。
        if (only is IfStatementSyntax { Else: null, Statement: var inner })
        {
            only = inner is BlockSyntax { Statements: [var single] } ? single : inner;
        }

        if (only is not ExpressionStatementSyntax { Expression: var expression } || DisposedLocal(context, expression) is not { } local)
        {
            return;
        }

        var location = Location.Create(statement.SyntaxTree, Microsoft.CodeAnalysis.Text.TextSpan.FromBounds(statement.TryKeyword.SpanStart, statement.Finally!.FinallyKeyword.Span.End));
        context.ReportDiagnostic(Diagnostic.Create(
            ReviewLensRules.UsingInsteadOfTryFinally, location, ReviewLensRules.Suggest(UsingSuggestion(local)), local.Name));
    }

    /// <summary>變數是以單一宣告建立時，直接寫出 using 宣告；否則說明做法。</summary>
    private static string UsingSuggestion(ILocalSymbol local)
    {
        var example = local.DeclaringSyntaxReferences is [var reference] &&
                      reference.GetSyntax() is VariableDeclaratorSyntax { Initializer: not null, Parent: VariableDeclarationSyntax { Variables.Count: 1 } declaration }
                      && declaration.Parent is LocalDeclarationStatementSyntax
            ? $"using {declaration};"
            : $"using var {local.Name} = ...;";

        return $"移除 try-finally，改用 using 宣告，例如：{example}（離開範圍時會自動呼叫 Dispose）。";
    }

    private static ILocalSymbol? DisposedLocal(SyntaxNodeAnalysisContext context, ExpressionSyntax expression)
    {
        ExpressionSyntax? receiver = expression switch
        {
            InvocationExpressionSyntax { ArgumentList.Arguments.Count: 0, Expression: MemberAccessExpressionSyntax { Name.Identifier.ValueText: "Dispose" } member } => member.Expression,
            ConditionalAccessExpressionSyntax { WhenNotNull: InvocationExpressionSyntax { ArgumentList.Arguments.Count: 0, Expression: MemberBindingExpressionSyntax { Name.Identifier.ValueText: "Dispose" } } } conditional => conditional.Expression,
            _ => null,
        };

        return receiver is IdentifierNameSyntax &&
               context.SemanticModel.GetSymbolInfo(receiver, context.CancellationToken).Symbol is ILocalSymbol local
            ? local
            : null;
    }

    /// <summary>
    /// RL2007：以 <c>+</c> 串接字串常值與其他值時，改用字串插值。只回報最外層的串接；
    /// 全部是常數的串接（例如把長字串拆成多行）不回報。
    /// 組合 SQL 指令的串接也不回報：改成插值一樣有 SQL Injection 的風險，應改用參數化命令（由 CA2100／CA3001 回報）。
    /// </summary>
    private static void AnalyzeStringConcatenation(SyntaxNodeAnalysisContext context)
    {
        var binary = (BinaryExpressionSyntax)context.Node;
        if ((binary.Parent is BinaryExpressionSyntax { RawKind: (int)SyntaxKind.AddExpression } parent && IsString(context, parent)) ||
            !IsString(context, binary) ||
            context.SemanticModel.GetConstantValue(binary, context.CancellationToken).HasValue ||
            SqlStrings.IsDynamicSql(binary))
        {
            return;
        }

        var operands = Operands(binary).ToList();
        if (operands.Any(o => o is LiteralExpressionSyntax { RawKind: (int)SyntaxKind.StringLiteralExpression }) &&
            operands.Any(o => !context.SemanticModel.GetConstantValue(o, context.CancellationToken).HasValue))
        {
            var suggestion = ToInterpolatedString(operands) is { } interpolated
                ? $"改用字串插值，例如：{interpolated}"
                : "改用字串插值（$\"...{變數}...\"）串接字串。";
            context.ReportDiagnostic(Diagnostic.Create(ReviewLensRules.StringInterpolation, binary.GetLocation(), ReviewLensRules.Suggest(suggestion)));
        }
    }

    /// <summary>把 <c>"Hello, " + name + "!"</c> 改寫為 <c>$"Hello, {name}!"</c>；逐字或原始字串常值、跨行的運算式不改寫。</summary>
    internal static string? ToInterpolatedString(IEnumerable<ExpressionSyntax> operands)
    {
        var builder = new StringBuilder("$\"");
        foreach (var operand in operands)
        {
            if (operand is LiteralExpressionSyntax { RawKind: (int)SyntaxKind.StringLiteralExpression } literal)
            {
                var text = literal.Token.Text;
                if (text.Length < 2 || text[0] != '"' || text.StartsWith("\"\"\"", StringComparison.Ordinal))
                {
                    return null;
                }

                builder.Append(text[1..^1].Replace("{", "{{", StringComparison.Ordinal).Replace("}", "}}", StringComparison.Ordinal));
            }
            else
            {
                var expression = operand.ToString();
                if (expression.Contains('\n', StringComparison.Ordinal))
                {
                    return null;
                }

                // 插值中的 : 會被當成格式字串，條件運算式與含 :: 的名稱要加括號。
                builder.Append('{').Append(expression.Contains(':', StringComparison.Ordinal) ? $"({expression})" : expression).Append('}');
            }
        }

        return builder.Append('"').ToString();
    }

    private static IEnumerable<ExpressionSyntax> Operands(BinaryExpressionSyntax binary)
    {
        foreach (var side in new[] { binary.Left, binary.Right })
        {
            if (side is BinaryExpressionSyntax { RawKind: (int)SyntaxKind.AddExpression } nested)
            {
                foreach (var operand in Operands(nested))
                {
                    yield return operand;
                }
            }
            else
            {
                yield return side;
            }
        }
    }

    private static bool IsString(SyntaxNodeAnalysisContext context, ExpressionSyntax expression) =>
        context.SemanticModel.GetTypeInfo(expression, context.CancellationToken).Type?.SpecialType == SpecialType.System_String;

    /// <summary>
    /// RL2008：在迴圈中以 <c>s += x</c> 或 <c>s = s + x</c> 累加字串時，改用 <c>StringBuilder</c>。
    /// 只回報在迴圈外宣告的變數或欄位（迴圈內宣告的變數每次都重新開始，不是累加）。
    /// </summary>
    private static void AnalyzeStringAppend(SyntaxNodeAnalysisContext context)
    {
        var assignment = (AssignmentExpressionSyntax)context.Node;
        if (!IsString(context, assignment.Left) ||
            context.SemanticModel.GetSymbolInfo(assignment.Left, context.CancellationToken).Symbol is not { Kind: SymbolKind.Local or SymbolKind.Field } target)
        {
            return;
        }

        if (assignment.IsKind(SyntaxKind.SimpleAssignmentExpression) &&
            !(assignment.Right is BinaryExpressionSyntax { RawKind: (int)SyntaxKind.AddExpression } add &&
              Operands(add).FirstOrDefault() is { } first &&
              SymbolEqualityComparer.Default.Equals(context.SemanticModel.GetSymbolInfo(first, context.CancellationToken).Symbol, target)))
        {
            return;
        }

        var loop = EnclosingLoop(assignment);
        if (loop is null || target is ILocalSymbol { DeclaringSyntaxReferences: [var reference] } && loop.Span.Contains(reference.Span))
        {
            return;
        }

        context.ReportDiagnostic(Diagnostic.Create(
            ReviewLensRules.StringBuilderInLoop, assignment.GetLocation(),
            ReviewLensRules.Suggest($"在迴圈前建立 StringBuilder（例如 StringBuilder builder = new();），迴圈內改用 builder.Append(...)，迴圈結束後再以 builder.ToString() 取得 '{target.Name}' 的結果。"),
            target.Name));
    }

    /// <summary>找出包含這個運算式的迴圈；遇到 Lambda、區域函式或方法就停止（不同的執行範圍）。</summary>
    private static SyntaxNode? EnclosingLoop(SyntaxNode node)
    {
        for (var current = node.Parent; current is not null; current = current.Parent)
        {
            switch (current)
            {
                case ForStatementSyntax or CommonForEachStatementSyntax or WhileStatementSyntax or DoStatementSyntax:
                    return current;
                case AnonymousFunctionExpressionSyntax or LocalFunctionStatementSyntax or MemberDeclarationSyntax:
                    return null;
            }
        }

        return null;
    }

    /// <summary>
    /// RL2011：使用 <c>Func&lt;&gt;</c>／<c>Action&lt;&gt;</c>，而不是定義委派型別。
    /// 參數有 ref／out／in／params、回傳 ref、使用指標，或超過 16 個參數時，Func／Action 無法表達，不回報。
    /// </summary>
    private static void AnalyzeDelegate(SyntaxNodeAnalysisContext context)
    {
        var declaration = (DelegateDeclarationSyntax)context.Node;
        if (context.SemanticModel.GetDeclaredSymbol(declaration, context.CancellationToken) is not { } type ||
            type.DelegateInvokeMethod is not { } invoke ||
            invoke.Parameters.Length > 16 || invoke.ReturnsByRef || invoke.ReturnsByRefReadonly ||
            invoke.Parameters.Any(p => p.RefKind != RefKind.None || p.IsParams || p.Type is IPointerTypeSymbol or IFunctionPointerTypeSymbol || p.Type.IsRefLikeType) ||
            invoke.ReturnType is IPointerTypeSymbol or IFunctionPointerTypeSymbol || invoke.ReturnType.IsRefLikeType ||
            type.GetAttributes().Any(a => a.AttributeClass?.Name == "UnmanagedFunctionPointerAttribute"))
        {
            return;
        }

        var arguments = invoke.Parameters.Select(p => p.Type).ToList();
        if (!invoke.ReturnsVoid)
        {
            arguments.Add(invoke.ReturnType);
        }

        var display = arguments.Select(t => t.ToMinimalDisplayString(context.SemanticModel, declaration.SpanStart)).ToList();
        var suggestion = invoke.ReturnsVoid
            ? display.Count == 0 ? "Action" : $"Action<{string.Join(", ", display)}>"
            : $"Func<{string.Join(", ", display)}>";

        context.ReportDiagnostic(Diagnostic.Create(
            ReviewLensRules.FuncAndActionDelegates, declaration.Identifier.GetLocation(),
            ReviewLensRules.Suggest($"移除委派型別 '{type.Name}' 的宣告，使用的地方改用 '{suggestion}'。"),
            type.Name, suggestion));
    }
}

/// <summary>RL2009、RL2010：C# 程式碼慣例的「Style guidelines」（Layout conventions、Comment style）。</summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class StyleGuidelinesAnalyzer : DiagnosticAnalyzer
{
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
        [ReviewLensRules.OneDeclarationPerLine, ReviewLensRules.CommentOnSeparateLine];

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterSyntaxNodeAction(AnalyzeDeclaration, SyntaxKind.VariableDeclaration);
        context.RegisterSyntaxTreeAction(AnalyzeComments);
    }

    /// <summary>RL2009：同一行宣告多個變數或欄位（<c>int x = 1, y = 2;</c>）。<c>for</c> 迴圈的初始化不回報。</summary>
    private static void AnalyzeDeclaration(SyntaxNodeAnalysisContext context)
    {
        var declaration = (VariableDeclarationSyntax)context.Node;
        if (declaration.Variables.Count < 2 || declaration.Parent is ForStatementSyntax or UsingStatementSyntax or FixedStatementSyntax)
        {
            return;
        }

        var lines = declaration.Variables.Select(v => v.GetLocation().GetLineSpan().StartLinePosition.Line).ToList();
        if (lines.Distinct().Count() < lines.Count)
        {
            var names = string.Join(", ", declaration.Variables.Select(v => v.Identifier.ValueText));
            var separate = string.Join("\n", declaration.Variables.Select(v => $"{declaration.Type} {v};"));
            context.ReportDiagnostic(Diagnostic.Create(
                ReviewLensRules.OneDeclarationPerLine, declaration.GetLocation(),
                ReviewLensRules.Suggest($"分成多行，每行只宣告一個：\n{separate}"), names));
        }
    }

    /// <summary>RL2010：註解放在程式碼的同一行後面（<c>x = 1; // note</c>）。XML 文件註解與前置處理指示詞後的註解不回報。</summary>
    private static void AnalyzeComments(SyntaxTreeAnalysisContext context)
    {
        var root = context.Tree.GetRoot(context.CancellationToken);
        var text = context.Tree.GetText(context.CancellationToken);

        foreach (var trivia in root.DescendantTrivia(descendIntoTrivia: false))
        {
            if (!trivia.IsKind(SyntaxKind.SingleLineCommentTrivia) && !trivia.IsKind(SyntaxKind.MultiLineCommentTrivia))
            {
                continue;
            }

            var line = text.Lines.GetLineFromPosition(trivia.SpanStart);
            var before = text.ToString(Microsoft.CodeAnalysis.Text.TextSpan.FromBounds(line.Start, trivia.SpanStart)).Trim();
            if (before.Length == 0 || before.StartsWith('#') || before.StartsWith("//", StringComparison.Ordinal) || before.EndsWith("*/", StringComparison.Ordinal))
            {
                continue;
            }

            var comment = trivia.ToString();
            comment = comment.Length <= 80 ? comment : comment[..80] + "…";
            context.ReportDiagnostic(Diagnostic.Create(
                ReviewLensRules.CommentOnSeparateLine, trivia.GetLocation(),
                ReviewLensRules.Suggest($"將註解 {comment} 移到這行程式碼的上一行。")));
        }
    }
}
