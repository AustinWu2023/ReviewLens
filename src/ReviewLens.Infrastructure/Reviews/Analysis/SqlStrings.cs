using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ReviewLens.Infrastructure.Reviews.Analysis;

/// <summary>
/// 判斷字串是否在組合 SQL 指令（只看語法，不建立 Compilation）。
/// 用於兩個地方：RL2007 不建議把 SQL 串接改成字串插值（插值一樣有 SQL Injection 的風險）；
/// 規範查詢在程式碼組合 SQL 時，送出「使用參數化命令」的規範。
/// </summary>
internal static partial class SqlStrings
{
    /// <summary>EF Core 直接執行 SQL 字串的方法；不含 FromSql／ExecuteSql（它們會把插值轉成參數）。</summary>
    private static readonly HashSet<string> RawSqlMethods = new(StringComparer.Ordinal)
    {
        "FromSqlRaw", "ExecuteSqlRaw", "ExecuteSqlRawAsync", "SqlQueryRaw",
    };

    /// <summary>EF Core 會把插值字串轉成參數的方法（<c>FromSql($"... {name}")</c> 是安全的寫法）。</summary>
    private static readonly HashSet<string> ParameterizingSqlMethods = new(StringComparer.Ordinal)
    {
        "FromSql", "FromSqlInterpolated", "ExecuteSql", "ExecuteSqlAsync", "ExecuteSqlInterpolated", "ExecuteSqlInterpolatedAsync", "SqlQuery",
    };

    /// <summary>
    /// 文字是 SQL 指令（不分大小寫）：<c>SELECT … FROM</c>、<c>INSERT INTO</c>、<c>UPDATE … SET</c>、<c>DELETE FROM</c>、
    /// <c>MERGE INTO</c>、<c>EXEC 程序名稱</c>。只看開頭的單字會把「Update available」這類一般文字當成 SQL。
    /// </summary>
    public static bool LooksLikeSql(string text) => SqlCommand().IsMatch(text);

    /// <summary>
    /// 以串接或插值組合、而且開頭是 SQL 指令的字串，例如 <c>"SELECT ... '" + name + "'"</c>、<c>$"DELETE ... {id}"</c>；
    /// 或直接傳給 EF Core <c>FromSqlRaw</c> 等方法的串接與插值字串。全部是常值的字串，以及傳給 <c>FromSql</c> 等會轉成參數的插值字串不算。
    /// </summary>
    public static bool IsDynamicSql(ExpressionSyntax expression) => expression switch
    {
        BinaryExpressionSyntax { RawKind: (int)SyntaxKind.AddExpression } binary =>
            Operands(binary).Any(o => o is not LiteralExpressionSyntax) &&
            (LooksLikeSql(CombinedText(binary)) || IsRawSqlArgument(binary)),
        InterpolatedStringExpressionSyntax interpolated =>
            interpolated.Contents.Any(c => c is InterpolationSyntax) && !IsArgumentOf(interpolated, ParameterizingSqlMethods) &&
            (LooksLikeSql(CombinedText(interpolated)) || IsRawSqlArgument(interpolated)),
        _ => false,
    };

    /// <summary>程式碼中有以串接或插值組合的 SQL 字串（只看最外層的串接）。</summary>
    public static bool ContainsDynamicSql(SyntaxNode root) =>
        root.DescendantNodes().OfType<ExpressionSyntax>().Any(e =>
            e is BinaryExpressionSyntax { Parent: not BinaryExpressionSyntax { RawKind: (int)SyntaxKind.AddExpression } } or InterpolatedStringExpressionSyntax &&
            IsDynamicSql(e));

    /// <summary>把串接或插值的文字合起來，非常值的部分以 <c>x</c> 代替（<c>"SELECT " + cols + " FROM T"</c> → <c>SELECT x FROM T</c>）。</summary>
    private static string CombinedText(BinaryExpressionSyntax binary) =>
        string.Concat(Operands(binary).Select(o =>
            o is LiteralExpressionSyntax { RawKind: (int)SyntaxKind.StringLiteralExpression } literal ? literal.Token.ValueText : "x"));

    private static string CombinedText(InterpolatedStringExpressionSyntax interpolated) =>
        string.Concat(interpolated.Contents.Select(c => c is InterpolatedStringTextSyntax text ? text.TextToken.ValueText : "x"));

    private static bool IsRawSqlArgument(ExpressionSyntax expression) => IsArgumentOf(expression, RawSqlMethods);

    private static bool IsArgumentOf(ExpressionSyntax expression, HashSet<string> methods) =>
        expression.Parent is ArgumentSyntax { Parent.Parent: InvocationExpressionSyntax invocation } &&
        invocation.Expression switch
        {
            MemberAccessExpressionSyntax member => methods.Contains(member.Name.Identifier.ValueText),
            IdentifierNameSyntax name => methods.Contains(name.Identifier.ValueText),
            _ => false,
        };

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

    /// <summary>SELECT 清單中的一個欄位：<c>*</c>、<c>Name</c>、<c>u.Name</c>、<c>[Name]</c>、<c>COUNT(*)</c>，可加 <c>AS 別名</c>。</summary>
    private const string Column = @"[\w\[\].""@()*]+(\s+AS\s+\w+)?";

    [GeneratedRegex(
        @"^\s*(SELECT\s+(DISTINCT\s+|TOP\s*\(?\d+\)?\s+)?" + Column + @"(\s*,\s*" + Column + @")*\s+FROM\s+[\w\[@#""]" +
        @"|INSERT\s+INTO\b|UPDATE\s+\S+\s+SET\b|DELETE\s+FROM\b|MERGE\s+INTO\b|EXEC(UTE)?\s+[\w\[@])",
        RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex SqlCommand();
}
