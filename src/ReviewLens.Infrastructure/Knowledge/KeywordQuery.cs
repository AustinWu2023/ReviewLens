using System.Text.RegularExpressions;

namespace ReviewLens.Infrastructure.Knowledge;

/// <summary>
/// 把查詢文字轉成 PostgreSQL 全文檢索的 tsquery。
/// 知識庫是英文文件，所以只取英數字詞（識別字、規則編號、英文術語），中文交給向量檢索；
/// 詞與詞之間用 OR，讓「中文描述 + ConfigureAwait」這類查詢也能比對到。
/// </summary>
public static partial class KeywordQuery
{
    /// <summary>沒有可用的英數字詞時回傳 null。</summary>
    public static string? ToTsQuery(string query)
    {
        var terms = Term().Matches(query)
            .Select(m => m.Value.ToLowerInvariant())
            .Where(t => t.Length >= 2)
            .Distinct()
            .ToList();

        return terms.Count == 0 ? null : string.Join(" | ", terms);
    }

    [GeneratedRegex("[A-Za-z0-9]+")]
    private static partial Regex Term();
}
