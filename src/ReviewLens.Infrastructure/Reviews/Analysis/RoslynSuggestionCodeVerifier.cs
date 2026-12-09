using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using ReviewLens.Application.Reviews;

namespace ReviewLens.Infrastructure.Reviews.Analysis;

/// <summary>
/// 以 Roslyn 確認 AI 建議中的程式碼片段：把片段放到建議所在的那一行推測繫結（speculative binding，看得到那裡的區域變數），
/// 只回報一定無法編譯的寫法：
/// <list type="bullet">
/// <item>以 new 建立抽象類別、介面或靜態類別（例如 new DbParameter { ... }）。</item>
/// <item>存取 .NET 型別沒有的屬性或欄位。</item>
/// <item>呼叫 System.* 型別沒有的方法（例如 DbParameterCollection.AddWithValue）；方法可能是擴充方法，因此檔案有無法解析的 using、
/// 參考元件中有同名的擴充方法（可能在其他檔案 using），或方法名稱是常見套件（Dapper、EF Core）的擴充方法時不回報。</item>
/// </list>
/// 只寫出名稱、沒有呼叫或指派的片段（例如「不要使用 services.GetRequiredService」）是在描述目前的程式碼，不檢查成員。
/// 名稱無法解析、型別定義在使用者的程式碼中（可能有其他檔案的 partial 或擴充方法）時都不回報。只建立 Compilation，不執行程式碼。
/// </summary>
public sealed partial class RoslynSuggestionCodeVerifier : ISuggestionCodeVerifier
{
    /// <summary>常見套件在 .NET 型別上的擴充方法：套件沒有參考時看不到，但在使用者的專案中存在。</summary>
    private static readonly IReadOnlySet<string> PackageExtensionMethods = new HashSet<string>(StringComparer.Ordinal)
    {
        // Dapper（IDbConnection）
        "Query", "QueryAsync", "QueryFirst", "QueryFirstAsync", "QueryFirstOrDefault", "QueryFirstOrDefaultAsync", "QuerySingle", "QuerySingleAsync",
        "QuerySingleOrDefault", "QuerySingleOrDefaultAsync", "QueryMultiple", "QueryMultipleAsync", "Execute", "ExecuteAsync", "ExecuteScalar",
        "ExecuteScalarAsync", "ExecuteReader", "ExecuteReaderAsync",

        // EF Core（IQueryable、IEnumerable）
        "Include", "ThenInclude", "AsNoTracking", "AsNoTrackingWithIdentityResolution", "AsTracking", "AsSplitQuery", "AsSingleQuery", "TagWith",
        "IgnoreQueryFilters", "ToListAsync", "ToArrayAsync", "ToDictionaryAsync", "ToHashSetAsync", "FirstAsync", "FirstOrDefaultAsync", "SingleAsync",
        "SingleOrDefaultAsync", "LastAsync", "LastOrDefaultAsync", "AnyAsync", "AllAsync", "CountAsync", "LongCountAsync", "SumAsync", "MinAsync",
        "MaxAsync", "AverageAsync", "ContainsAsync", "ForEachAsync", "LoadAsync", "ExecuteUpdate", "ExecuteUpdateAsync", "ExecuteDelete",
        "ExecuteDeleteAsync", "FromSql", "FromSqlRaw", "FromSqlInterpolated", "SqlQuery", "SqlQueryRaw", "AsAsyncEnumerable",
    };

    /// <summary>參考元件中所有擴充方法的名稱（例如 GetRequiredService、Select）。</summary>
    private static readonly Lazy<IReadOnlySet<string>> ReferencedExtensionMethods = new(LoadExtensionMethodNames);

    public IReadOnlyList<string?> Verify(SourceFile file, ProjectSettings? settings, IReadOnlyList<SuggestionLocation> suggestions)
    {
        var snippets = suggestions.Select(s => Snippets(s.Suggestion).Select(ParseBlock).OfType<BlockSyntax>().ToList()).ToList();
        if (snippets.All(s => s.Count == 0))
        {
            return suggestions.Select(_ => (string?)null).ToList();
        }

        var project = settings?.ProjectFile;
        var parseOptions = ProjectCompilation.ParseOptions(project);
        var tree = CSharpSyntaxTree.ParseText(file.Code, parseOptions, path: ProjectCompilation.TreePath(file.FileName));
        var globalUsings = CSharpSyntaxTree.ParseText(ProjectCompilation.GlobalUsings(project), parseOptions, path: ProjectCompilation.TreePath("ImplicitUsings.g.cs"));
        var compilation = CSharpCompilation.Create(
            "ReviewLensSuggestion",
            [globalUsings, tree],
            RoslynCodeAnalyzer.References,
            new CSharpCompilationOptions(ProjectCompilation.OutputKindFor([tree], CancellationToken.None))
                .WithNullableContextOptions(ProjectCompilation.Nullable(project)));
        var model = compilation.GetSemanticModel(tree);
        var hasUnresolvedUsings = HasUnresolvedUsings(compilation, globalUsings) || HasUnresolvedUsings(compilation, tree);

        return suggestions.Select((suggestion, i) =>
        {
            if (snippets[i].Count == 0 || PositionFor(tree, suggestion.Line) is not { } position)
            {
                return null;
            }

            return snippets[i]
                .Select(block => model.TryGetSpeculativeSemanticModel(position, block, out var speculative) ? FindProblem(speculative, block, hasUnresolvedUsings) : null)
                .FirstOrDefault(problem => problem is not null);
        }).ToList();
    }

    /// <summary>
    /// 建議中可能是程式碼的片段：``` 區塊、`行內程式碼`，以及反引號之外、不含中文的連續文字（模型常直接寫「例如：command.Parameters.Add(...)」）。
    /// </summary>
    public static IEnumerable<string> Snippets(string suggestion)
    {
        var fenced = FencedCode().Matches(suggestion).Select(m => m.Groups["code"].Value).ToList();
        var withoutFenced = FencedCode().Replace(suggestion, "　");
        var inline = InlineCode().Matches(withoutFenced).Select(m => m.Groups["code"].Value).ToList();
        var prose = InlineCode().Replace(withoutFenced, "　");
        var plain = NonChineseRun().Matches(prose)
            .Select(m => m.Value.Trim().TrimEnd('.', ',', ':'))
            .Where(run => run.Length >= 6 && run.Any(char.IsAsciiLetter) && (run.Contains('(') || run.Contains('.')));

        return fenced.Concat(inline).Concat(plain).Select(s => s.Trim()).Where(s => s.Length > 0).Distinct();
    }

    /// <summary>可以完整解析成陳述式的片段（放進區塊，缺少的分號自動補上）；有語法錯誤的不檢查。</summary>
    public static BlockSyntax? ParseBlock(string snippet)
    {
        var text = snippet.EndsWith(';') || snippet.EndsWith('}') ? snippet : snippet + ";";
        var block = SyntaxFactory.ParseStatement("{\n" + text + "\n}") as BlockSyntax;
        return block is { ContainsDiagnostics: false } && block.FullSpan.Length == text.Length + 4 &&
               block.DescendantNodes().Any(n => n is MemberAccessExpressionSyntax or BaseObjectCreationExpressionSyntax)
            ? block
            : null;
    }

    /// <summary>推測繫結的位置：這一行所在的陳述式；這一行是方法的宣告時，用方法本體的第一個陳述式。都沒有時不檢查。</summary>
    private static int? PositionFor(SyntaxTree tree, int line)
    {
        var text = tree.GetText();
        if (line < 1 || line > text.Lines.Count)
        {
            return null;
        }

        var span = text.Lines[line - 1].Span;
        var root = tree.GetRoot();
        var token = root.FindToken(span.Start + (text.ToString(span).Length - text.ToString(span).TrimStart().Length));
        if (token.Parent?.AncestorsAndSelf().OfType<StatementSyntax>().FirstOrDefault(s => s is not BlockSyntax) is { } statement)
        {
            return statement.SpanStart;
        }

        var body = token.Parent?.AncestorsAndSelf().Select(n => n switch
        {
            BaseMethodDeclarationSyntax m => m.Body,
            LocalFunctionStatementSyntax f => f.Body,
            AccessorDeclarationSyntax a => a.Body,
            _ => null,
        }).FirstOrDefault(b => b is not null);
        return body is null ? null : body.Statements.FirstOrDefault()?.SpanStart ?? body.CloseBraceToken.SpanStart;
    }

    private static string? FindProblem(SemanticModel model, BlockSyntax block, bool hasUnresolvedUsings)
    {
        foreach (var node in block.DescendantNodes())
        {
            switch (node)
            {
                case ObjectCreationExpressionSyntax creation when CreatedType(model, creation) is { } type && !IsUnresolved(type):
                    if (type.TypeKind == TypeKind.Interface)
                    {
                        return $"{Display(type)} 是介面，無法以 new 建立";
                    }

                    if (type.TypeKind == TypeKind.Class && type.IsStatic)
                    {
                        return $"{Display(type)} 是靜態類別，無法以 new 建立";
                    }

                    if (type.TypeKind == TypeKind.Class && type.IsAbstract)
                    {
                        return $"{Display(type)} 是抽象類別，無法以 new 建立";
                    }

                    break;

                case MemberAccessExpressionSyntax { RawKind: (int)SyntaxKind.SimpleMemberAccessExpression } access when MissingMember(model, access, hasUnresolvedUsings) is { } problem:
                    return problem;
            }
        }

        return null;
    }

    /// <summary>new 的型別：無法建立的型別（抽象、介面、靜態）在 GetSymbolInfo 中只會是候選。</summary>
    private static INamedTypeSymbol? CreatedType(SemanticModel model, ObjectCreationExpressionSyntax creation)
    {
        var info = model.GetSymbolInfo(creation.Type);
        return info.Symbol as INamedTypeSymbol ??
               info.CandidateSymbols.OfType<INamedTypeSymbol>().FirstOrDefault() ??
               model.GetTypeInfo(creation).Type as INamedTypeSymbol;
    }

    /// <summary>成員確定不存在：接收者的型別已解析、來自參考元件（不是使用者的程式碼），而且找不到任何同名的成員。</summary>
    private static string? MissingMember(SemanticModel model, MemberAccessExpressionSyntax access, bool hasUnresolvedUsings)
    {
        var info = model.GetSymbolInfo(access);
        if (info.Symbol is not null || info.CandidateSymbols.Length > 0)
        {
            return null;
        }

        var receiverSymbol = model.GetSymbolInfo(access.Expression).Symbol;
        if (receiverSymbol is INamespaceSymbol)
        {
            return null;
        }

        var receiverType = receiverSymbol as INamedTypeSymbol ?? model.GetTypeInfo(access.Expression).Type;
        if (receiverType is null || IsUnresolved(receiverType) || receiverType.TypeKind == TypeKind.Dynamic ||
            receiverType.Locations.Any(l => l.IsInSource))
        {
            return null;
        }

        var name = access.Name.Identifier.ValueText;
        var invoked = access.Parent is InvocationExpressionSyntax invocation && invocation.Expression == access;
        if (!invoked && access.Parent is ExpressionStatementSyntax)
        {
            return null;
        }

        if (invoked && (hasUnresolvedUsings || PackageExtensionMethods.Contains(name) || ReferencedExtensionMethods.Value.Contains(name) ||
                        receiverType.ContainingNamespace?.ToDisplayString() is not { } ns || !(ns == "System" || ns.StartsWith("System.", StringComparison.Ordinal))))
        {
            return null;
        }

        if (!model.LookupSymbols(access.Name.SpanStart, receiverType, name, includeReducedExtensionMethods: true).IsEmpty)
        {
            return null;
        }

        return $"{Display(receiverType)} 沒有 {name} {(invoked ? "方法" : "成員")}";
    }

    private static IReadOnlySet<string> LoadExtensionMethodNames()
    {
        var compilation = CSharpCompilation.Create("ReviewLensExtensions", references: RoslynCodeAnalyzer.References);
        var names = new HashSet<string>(StringComparer.Ordinal);
        var namespaces = new Stack<INamespaceSymbol>([compilation.GlobalNamespace]);
        while (namespaces.TryPop(out var ns))
        {
            foreach (var member in ns.GetMembers())
            {
                if (member is INamespaceSymbol child)
                {
                    namespaces.Push(child);
                }
                else if (member is INamedTypeSymbol { IsStatic: true, MightContainExtensionMethods: true } type)
                {
                    names.UnionWith(type.GetMembers().OfType<IMethodSymbol>().Where(m => m.IsExtensionMethod).Select(m => m.Name));
                }
            }
        }

        return names;
    }

    /// <summary>檔案（或全域 using）有無法解析的 using：可能引入看不到的擴充方法。</summary>
    private static bool HasUnresolvedUsings(Compilation compilation, SyntaxTree tree)
    {
        var model = compilation.GetSemanticModel(tree);
        return tree.GetRoot().DescendantNodes().OfType<UsingDirectiveSyntax>()
            .Any(u => u.NamespaceOrType is { } name && model.GetSymbolInfo(name).Symbol is null);
    }

    private static bool IsUnresolved(ITypeSymbol type) =>
        type.TypeKind == TypeKind.Error || type is INamedTypeSymbol { TypeArguments: var arguments } && arguments.Any(IsUnresolved);

    private static string Display(ITypeSymbol type) => type.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat);

    [GeneratedRegex(@"```[A-Za-z#]*\s*\n?(?<code>.*?)```", RegexOptions.Singleline)]
    private static partial Regex FencedCode();

    [GeneratedRegex(@"`(?<code>[^`\n]+)`")]
    private static partial Regex InlineCode();

    /// <summary>不含中文、全形標點與換行的連續文字。</summary>
    [GeneratedRegex(@"[^　-〿㐀-鿿＀-￯\n]+")]
    private static partial Regex NonChineseRun();
}
