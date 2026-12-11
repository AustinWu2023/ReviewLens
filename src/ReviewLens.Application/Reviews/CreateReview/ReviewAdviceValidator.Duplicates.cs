using System.Text.RegularExpressions;
using ReviewLens.Domain.Reviews;
using DomainEvidence = ReviewLens.Domain.Reviews.EvidenceLevel;

namespace ReviewLens.Application.Reviews.CreateReview;

/// <summary>
/// 合併重複的 AI 建議。AI 規範檢查對每個檢索到的規範片段各問一次模型，彼此看不到對方的結果；
/// 同一段程式碼同時違反兩個相關的片段時（例如 N+1 同時對到 Efficient Querying 的「Load related entities eagerly」與
/// 「Beware of lazy loading」），每次檢查都會回報一次，畫面上就出現兩個講同一件事的建議。
/// 同一段規範也可能分別點出同一個問題相鄰的幾行（例如 N+1 的第 8 行讀取客戶、第 11 行在迴圈內查詢訂單）。
/// </summary>
public static partial class ReviewAdviceValidator
{
    /// <summary>
    /// 兩個建議的行號範圍要幾乎相同才可能是同一個問題（重疊行數 ÷ 合併後行數）。
    /// 整個方法（第 6～12 行）的「過度平行化」和其中一行（第 10 行）的「寫入共享記憶體」引用同一份文件，但是不同的問題。
    /// </summary>
    internal const double DuplicateLineSimilarity = 0.5;

    /// <summary>
    /// 引用同一段規範的建議，行號之間最多隔幾行仍視為同一個問題（例如第 8 行與第 11 行之間隔 2 行）。
    /// 只用在同一段規範：不同段規範在相鄰的行各自回報，可能是不同的問題。
    /// </summary>
    internal const int DuplicateSectionLineGap = 2;

    /// <summary>
    /// 依序合併重複的建議，保留證據較強（有官方佐證優先）、嚴重程度較高的一個為主，行號取兩者的範圍，引用合併。
    /// 合併後的範圍變大，可能和其他建議變成同一個問題（第 8 行與第 11 行合併為第 8～11 行後，與第 9～13 行重疊一半），
    /// 所以重複比對到沒有可合併的為止。被合併的建議記在 <paramref name="rejectionDetails"/>（原因 DuplicateFinding），回傳合併的數量。
    /// </summary>
    internal static int MergeDuplicateFindings(List<AcceptedFinding> accepted, List<ReviewAdviceRejection> rejectionDetails)
    {
        var total = 0;
        int merged;
        do
        {
            merged = MergeOnce(accepted, rejectionDetails);
            total += merged;
        }
        while (merged > 0);

        return total;
    }

    private static int MergeOnce(List<AcceptedFinding> accepted, List<ReviewAdviceRejection> rejectionDetails)
    {
        var kept = new List<AcceptedFinding>();
        var merged = 0;
        foreach (var candidate in accepted)
        {
            var index = kept.FindIndex(k => IsSameIssue(k, candidate));
            if (index < 0)
            {
                kept.Add(candidate);
                continue;
            }

            var (primary, secondary) = Rank(candidate.Finding) < Rank(kept[index].Finding) ? (candidate, kept[index]) : (kept[index], candidate);

            // 比對後續建議時，沿用最早那一項點名的元素，不累加：一項同時點名 'amt' 和 'curr' 的建議併入 'amt' 之後，
            // 不能讓之後只講 'curr' 的建議也跟著併進來。
            kept[index] = Merge(primary, secondary) with { Identifiers = kept[index].Identifiers };
            rejectionDetails.Add(ToRejection(secondary.Item, secondary.Index, "DuplicateFinding"));
            merged++;
        }

        accepted.Clear();
        accepted.AddRange(kept);
        return merged;
    }

    /// <summary>
    /// 視為同一個問題，符合其中一種：
    /// <list type="bullet">
    /// <item>行號範圍幾乎相同，而且針對的程式碼元素不衝突；再加上引用同一份文件，或點名同一個程式碼元素。
    /// 例如同一行的參數 qty 和 prc 都引用 Naming Parameters，但點名不同的識別字，是兩個問題。</item>
    /// <item>引用同一段規範、行號相鄰（中間最多隔 <see cref="DuplicateSectionLineGap"/> 行），而且沒有點名不同的程式碼元素。
    /// 這裡的識別字要完全相同：相鄰兩行的列舉值 ClrRed 與 ClrGreen、屬性 Expires 與 ExpiresAt 是不同的問題。</item>
    /// </list>
    /// </summary>
    internal static bool IsSameIssue(AcceptedFinding a, AcceptedFinding b)
    {
        var subject = SameSubject(a.Identifiers, b.Identifiers);
        if (LineSimilarity(a.Finding.Lines, b.Finding.Lines) >= DuplicateLineSimilarity)
        {
            return subject ?? SharesDocument(a.Finding, b.Finding);
        }

        return subject != false
            && LineGap(a.Finding.Lines, b.Finding.Lines) <= DuplicateSectionLineGap
            && SharesSection(a.Finding, b.Finding)
            && !NamesDifferentIdentifiers(a.Identifiers, b.Identifiers);
    }

    /// <summary>兩個範圍之間隔了幾行；相鄰為 0，重疊時為負數。</summary>
    internal static int LineGap(LineRange a, LineRange b) => Math.Max(a.Start, b.Start) - Math.Min(a.End, b.End) - 1;

    /// <summary>重疊的行數 ÷ 兩者合併後的行數；沒有重疊時為 0。</summary>
    internal static double LineSimilarity(LineRange a, LineRange b)
    {
        var overlap = Math.Min(a.End, b.End) - Math.Max(a.Start, b.Start) + 1;
        if (overlap <= 0)
        {
            return 0;
        }

        var union = Math.Max(a.End, b.End) - Math.Min(a.Start, b.Start) + 1;
        return (double)overlap / union;
    }

    /// <summary>
    /// 是否針對同一個程式碼元素：任一邊沒有回報時無法判斷（null）。兩邊都是單純的識別字時，名稱相同、或較短的一個
    /// （至少 3 個字元）是另一個的一部分才算同一個（CalcTtl 與 Ttl）；qty 與 prc 是不同的元素（false）。
    /// 程式片段（例如 foreach (var post in blog.Posts)）的寫法每次不同，互相包含才算同一個，否則無法判斷（null）。
    /// </summary>
    internal static bool? SameSubject(IReadOnlyList<string> a, IReadOnlyList<string> b)
    {
        if (a.Count == 0 || b.Count == 0)
        {
            return null;
        }

        if (a.Any(x => b.Any(y => Contains(x, y))))
        {
            return true;
        }

        return a.All(IsPlainIdentifier) && b.All(IsPlainIdentifier) ? false : null;

        static bool Contains(string x, string y)
        {
            var (shorter, longer) = x.Length <= y.Length ? (x, y) : (y, x);
            return shorter.Equals(longer, StringComparison.OrdinalIgnoreCase)
                || (shorter.Length >= 3 && longer.Contains(shorter, StringComparison.OrdinalIgnoreCase));
        }
    }

    /// <summary>
    /// 建議點名的程式碼元素：規範檢查回報的 identifier，加上訊息中以引號標出的識別字（例如「參數名稱 'qty'」）。
    /// 去掉空白，讓同一段程式碼的不同排版可以比對。
    /// </summary>
    internal static IReadOnlyList<string> SubjectsOf(AdvisedFinding item, string message)
    {
        var subjects = new List<string>();
        if (Clean(item.Identifier, 200) is { } identifier)
        {
            subjects.Add(Whitespace().Replace(identifier, string.Empty));
        }

        subjects.AddRange(QuotedIdentifier().Matches(message).Select(m => m.Groups[1].Value));
        return subjects.Where(s => s.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static bool IsPlainIdentifier(string text) => PlainIdentifier().IsMatch(text);

    /// <summary>兩邊都只點名單純的識別字，而且沒有任何一個名稱完全相同（不分大小寫）。</summary>
    private static bool NamesDifferentIdentifiers(IReadOnlyList<string> a, IReadOnlyList<string> b) =>
        a.Count > 0 && b.Count > 0 && a.All(IsPlainIdentifier) && b.All(IsPlainIdentifier)
        && !a.Intersect(b, StringComparer.OrdinalIgnoreCase).Any();

    /// <summary>引用同一份文件的同一段（標題相同）。</summary>
    private static bool SharesSection(ReviewFinding a, ReviewFinding b) =>
        a.References.Select(SectionOf).Intersect(b.References.Select(SectionOf)).Any();

    private static (string Document, string Title) SectionOf(FindingReference reference) =>
        (DocumentOf(reference.Url).ToLowerInvariant(), reference.Title);

    private static bool SharesDocument(ReviewFinding a, ReviewFinding b) =>
        a.References.Select(r => DocumentOf(r.Url)).Intersect(b.References.Select(r => DocumentOf(r.Url)), StringComparer.OrdinalIgnoreCase).Any();

    private static string DocumentOf(string url) => url.Split('#')[0];

    /// <summary>排序用：有官方佐證優先，再來是嚴重程度高的。數字小的優先；相同時保留先出現的。</summary>
    private static int Rank(ReviewFinding finding) =>
        ((finding.Evidence == DomainEvidence.GuidelineSupported ? 0 : 1) * 10) - (int)finding.Severity;

    private static AcceptedFinding Merge(AcceptedFinding primary, AcceptedFinding secondary)
    {
        var p = primary.Finding;
        var s = secondary.Finding;
        var references = p.References.Concat(s.References).DistinctBy(r => (r.Url, r.Title)).ToList();
        var finding = new ReviewFinding(
            new LineRange(Math.Min(p.Lines.Start, s.Lines.Start), Math.Max(p.Lines.End, s.Lines.End)),
            p.Severity,
            p.Category,
            p.Message,
            p.Suggestion ?? s.Suggestion,
            diagnosticId: null,
            references.Count > 0 ? DomainEvidence.GuidelineSupported : DomainEvidence.NeedsHumanReview,
            references);
        return primary with { Finding = finding };
    }

    [GeneratedRegex(@"^[A-Za-z_][A-Za-z0-9_]*$")]
    private static partial Regex PlainIdentifier();

    [GeneratedRegex(@"[`'‘“""]([A-Za-z_][A-Za-z0-9_]*)[`'’”""]")]
    private static partial Regex QuotedIdentifier();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();
}

/// <summary>通過驗證的 AI 建議，連同模型回應中的位置與點名的程式碼元素（合併重複的建議時使用）。</summary>
internal sealed record AcceptedFinding(AdvisedFinding Item, int Index, ReviewFinding Finding, IReadOnlyList<string> Identifiers);
