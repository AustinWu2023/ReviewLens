using ReviewLens.Application.Knowledge;

namespace ReviewLens.Application.Reviews;

/// <summary>
/// 由 LLM 讀程式碼，挑出可能違反的官方規範，補足規則查詢（<see cref="IGuidelineQueryBuilder"/>）沒有涵蓋的寫法。
/// 向量檢索對改寫過的說法排序不準（例如「Select projection」找不到「Project only properties you need」），
/// 因此不直接採用檢索結果，而是讓 LLM 從候選片段或章節目錄中挑選。
/// </summary>
public interface IGuidelineSelector
{
    /// <summary>以規範的口吻描述程式碼中可能的問題（每項一句英文，最多 3 項），作為檢索候選片段的查詢；沒有問題時回傳空清單。</summary>
    Task<IReadOnlyList<string>> DescribeProblemsAsync(string code, CancellationToken cancellationToken);

    /// <summary>從候選片段中挑出程式碼最可能違反的一段，回傳索引；都不適用時回傳 null。</summary>
    Task<int?> PickExcerptAsync(string code, IReadOnlyList<KnowledgeSearchHit> candidates, CancellationToken cancellationToken);

    /// <summary>從章節目錄中挑出程式碼最可能違反的章節（依相關程度排序，最多 3 個）；都不適用時回傳空清單。</summary>
    Task<IReadOnlyList<SectionPick>> PickSectionsAsync(string code, IReadOnlyList<GuidelineSection> sections, CancellationToken cancellationToken);
}

/// <summary>LLM 挑選的章節。</summary>
/// <param name="Index">章節在目錄中的索引（從 0 開始）。</param>
/// <param name="Problem">程式碼的問題（一句英文），用來在章節內挑出最接近的片段。</param>
public sealed record SectionPick(int Index, string Problem);
