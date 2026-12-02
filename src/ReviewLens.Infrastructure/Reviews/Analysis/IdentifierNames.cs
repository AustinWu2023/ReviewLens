using Microsoft.CodeAnalysis.CSharp;

namespace ReviewLens.Infrastructure.Reviews.Analysis;

/// <summary>
/// 依命名規則產生建議的識別碼名稱（RL1001～RL1006），讓修正方式由規則決定、不交給模型。
/// 只轉換大小寫、底線與前置詞，不改變單字本身。
/// </summary>
public static class IdentifierNames
{
    /// <summary>欄位常見的前置詞：m_（成員）、s_（static）、t_（thread static）與 _。</summary>
    private static readonly string[] FieldPrefixes = ["m_", "s_", "t_"];

    /// <summary>PascalCase：去掉欄位前置詞與底線，每個單字首字大寫（user_service → UserService、MAX_ATTEMPTS → MaxAttempts）。</summary>
    public static string ToPascalCase(string name) =>
        string.Concat(Words(name).Select(word => char.ToUpperInvariant(word[0]) + word[1..]));

    /// <summary>
    /// camelCase：PascalCase 後把開頭的大寫轉小寫。開頭是連續的大寫字母時（縮寫，例如 IOStream、ID），
    /// 整段縮寫轉小寫，只保留下一個單字的首字大寫（IOStream → ioStream、ID → id）。
    /// </summary>
    public static string ToCamelCase(string name)
    {
        var pascal = ToPascalCase(name);
        var upper = 0;
        while (upper < pascal.Length && char.IsUpper(pascal[upper]))
        {
            upper++;
        }

        var lower = upper switch
        {
            0 => 0,
            1 => 1,
            _ when upper == pascal.Length => upper,
            _ when char.IsLower(pascal[upper]) => upper - 1,
            _ => upper,
        };
        return pascal[..lower].ToLowerInvariant() + pascal[lower..];
    }

    /// <summary>建議的名稱必須是合法、不是關鍵字，而且與原本不同；否則回傳 null，不提供建議。</summary>
    public static string? Validate(string suggested, string original) =>
        suggested.Length > 0 && suggested != original && SyntaxFacts.IsValidIdentifier(suggested) &&
        SyntaxFacts.GetKeywordKind(suggested) == SyntaxKind.None
            ? suggested
            : null;

    /// <summary>去掉欄位前置詞後，以底線分隔成單字；全大寫的單字（MAX）只保留首字大寫（Max）。</summary>
    private static IEnumerable<string> Words(string name)
    {
        var core = FieldPrefixes.FirstOrDefault(p => name.StartsWith(p, StringComparison.Ordinal)) is { } prefix ? name[prefix.Length..] : name;
        return core.Split('_', StringSplitOptions.RemoveEmptyEntries)
            .Select(word => word.Length > 1 && word.All(c => !char.IsLetter(c) || char.IsUpper(c)) && word.Any(char.IsLetter)
                ? word[0] + word[1..].ToLowerInvariant()
                : word);
    }
}
