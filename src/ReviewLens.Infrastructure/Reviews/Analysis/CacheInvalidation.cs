using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ReviewLens.Infrastructure.Reviews.Analysis;

/// <summary>
/// 快取與資料不一致的語法訊號（ASP.NET Core HybridCache 文件 Remove cache entries by key：
/// "When the underlying data for a cache entry changes before it expires, remove the entry explicitly."）：
/// 類別持有快取（IDistributedCache、HybridCache、IMemoryCache、StackExchange.Redis 的 IDatabase），
/// 其中的方法寫入資料（SaveChanges、ExecuteUpdate、ExecuteNonQuery、Dapper 的 Execute 等），
/// 卻沒有在快取上呼叫 Remove、Set 等方法，也沒有呼叫同一個類別中會這麼做的方法。
/// 只看語法、一次一個檔案：看不到其他類別或訊息佇列是否另外清除快取，是否違反仍由模型依片段判斷。
/// </summary>
internal static class CacheInvalidation
{
    private static readonly HashSet<string> CacheTypes = new(StringComparer.Ordinal)
    {
        "IDistributedCache", "HybridCache", "IMemoryCache", "IDatabase", "IDatabaseAsync", "IConnectionMultiplexer",
    };

    private static readonly HashSet<string> DataWriteMethods = new(StringComparer.Ordinal)
    {
        "SaveChanges", "SaveChangesAsync", "ExecuteUpdate", "ExecuteUpdateAsync", "ExecuteDelete", "ExecuteDeleteAsync",
        "ExecuteNonQuery", "ExecuteNonQueryAsync", "Execute", "ExecuteAsync",
    };

    /// <summary>移除或更新快取項目的方法（IDistributedCache、HybridCache、IMemoryCache 與 StackExchange.Redis）。</summary>
    private static readonly HashSet<string> CacheUpdateMethods = new(StringComparer.Ordinal)
    {
        "Remove", "RemoveAsync", "RemoveByTagAsync", "Set", "SetAsync", "SetString", "SetStringAsync",
        "KeyDelete", "KeyDeleteAsync", "StringSet", "StringSetAsync",
    };

    /// <summary>寫入資料、但沒有移除或更新快取的呼叫（每個類別各自判斷）。</summary>
    public static IReadOnlyList<InvocationExpressionSyntax> WritesWithoutInvalidation(SyntaxNode root)
    {
        var writes = new List<InvocationExpressionSyntax>();
        foreach (var type in root.DescendantNodes().OfType<TypeDeclarationSyntax>())
        {
            var caches = CacheMembers(type);
            if (caches.Count == 0)
            {
                continue;
            }

            var methods = type.Members.OfType<MethodDeclarationSyntax>().ToList();
            bool UpdatesCache(SyntaxNode scope)
            {
                // 由快取取得的區域變數也算（var db = _redis.GetDatabase(); db.KeyDeleteAsync(...)）。
                var aliases = scope.DescendantNodes().OfType<VariableDeclaratorSyntax>()
                    .Where(v => v.Initializer?.Value is { } value && RootName(StripAwait(value)) is { } source && caches.Contains(source))
                    .Select(v => v.Identifier.ValueText)
                    .ToHashSet(StringComparer.Ordinal);
                return Invocations(scope).Any(i =>
                    i.Expression is MemberAccessExpressionSyntax member && CacheUpdateMethods.Contains(member.Name.Identifier.ValueText) &&
                    RootName(member.Expression) is { } name && (caches.Contains(name) || aliases.Contains(name)));
            }

            // 同一個類別中會移除或更新快取的方法（例如 InvalidateAsync），呼叫它也算。
            var invalidators = methods.Where(UpdatesCache).Select(m => m.Identifier.ValueText).ToHashSet(StringComparer.Ordinal);
            foreach (var method in methods)
            {
                var invocations = Invocations(method).ToList();
                if (UpdatesCache(method) || invocations.Any(i => CalledName(i) is { } called && invalidators.Contains(called)))
                {
                    continue;
                }

                writes.AddRange(invocations.Where(i =>
                    i.Expression is MemberAccessExpressionSyntax member && DataWriteMethods.Contains(member.Name.Identifier.ValueText) &&
                    !(RootName(member.Expression) is { } name && caches.Contains(name))));
            }
        }

        return writes;
    }

    /// <summary>型別為快取的欄位、屬性與（主要）建構函式參數的名稱。</summary>
    private static HashSet<string> CacheMembers(TypeDeclarationSyntax type)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        names.UnionWith(type.Members.OfType<FieldDeclarationSyntax>()
            .Where(f => IsCacheType(f.Declaration.Type))
            .SelectMany(f => f.Declaration.Variables.Select(v => v.Identifier.ValueText)));
        names.UnionWith(type.Members.OfType<PropertyDeclarationSyntax>().Where(p => IsCacheType(p.Type)).Select(p => p.Identifier.ValueText));
        names.UnionWith((type.ParameterList?.Parameters ?? [])
            .Concat(type.Members.OfType<ConstructorDeclarationSyntax>().SelectMany(c => c.ParameterList.Parameters))
            .Where(p => p.Type is not null && IsCacheType(p.Type))
            .Select(p => p.Identifier.ValueText));
        return names;
    }

    private static bool IsCacheType(TypeSyntax type) => type switch
    {
        IdentifierNameSyntax i => CacheTypes.Contains(i.Identifier.ValueText),
        QualifiedNameSyntax q => IsCacheType(q.Right),
        NullableTypeSyntax n => IsCacheType(n.ElementType),
        _ => false,
    };

    private static ExpressionSyntax StripAwait(ExpressionSyntax expression) =>
        expression is AwaitExpressionSyntax a ? a.Expression : expression;

    private static IEnumerable<InvocationExpressionSyntax> Invocations(SyntaxNode scope) =>
        scope.DescendantNodes().OfType<InvocationExpressionSyntax>();

    private static string? CalledName(InvocationExpressionSyntax invocation) => invocation.Expression switch
    {
        IdentifierNameSyntax i => i.Identifier.ValueText,
        MemberAccessExpressionSyntax { Expression: ThisExpressionSyntax, Name: var name } => name.Identifier.ValueText,
        _ => null,
    };

    /// <summary>運算式最左邊的名稱：_cache、this._cache → _cache、_redis.GetDatabase() → _redis。</summary>
    private static string? RootName(ExpressionSyntax expression) => expression switch
    {
        IdentifierNameSyntax i => i.Identifier.ValueText,
        MemberAccessExpressionSyntax { Expression: ThisExpressionSyntax, Name: var name } => name.Identifier.ValueText,
        MemberAccessExpressionSyntax m => RootName(m.Expression),
        InvocationExpressionSyntax i => RootName(i.Expression),
        _ => null,
    };
}
