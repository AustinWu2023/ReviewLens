namespace ReviewLens.Web.Reviews;

/// <summary>程式碼的一行，以及要標在這一行下方的問題。</summary>
/// <param name="Number">行號（從 1 開始）。</param>
/// <param name="Text">這一行的內容（不含換行字元）。</param>
/// <param name="Severity">涵蓋這一行的問題中最嚴重的等級；沒有問題時為 null。</param>
/// <param name="Annotations">在這一行結束的問題，顯示在這一行下方。</param>
public sealed record CodeLine(int Number, string Text, FindingSeverity? Severity, IReadOnlyList<FindingResponse> Annotations);

/// <summary>把 Review 的問題對應到程式碼的行，類似 Pull Request 的行內留言。</summary>
public static class ReviewLines
{
    /// <summary>
    /// 以 \n 分行（與 Roslyn 和 API 的行號一致）。問題標示 StartLine～EndLine 的範圍，內容顯示在 EndLine 下方；
    /// 行號超出程式碼範圍的問題放在最後一行。
    /// </summary>
    public static IReadOnlyList<CodeLine> Build(string code, IReadOnlyList<FindingResponse> findings)
    {
        var texts = code.Split('\n').Select(line => line.TrimEnd('\r')).ToArray();
        var lastLine = texts.Length;

        var annotations = findings
            .GroupBy(f => Math.Clamp(f.EndLine < f.StartLine ? f.StartLine : f.EndLine, 1, lastLine))
            .ToDictionary(g => g.Key, g => (IReadOnlyList<FindingResponse>)g.OrderByDescending(f => f.Severity).ThenBy(f => f.StartLine).ToList());

        var lines = new List<CodeLine>(texts.Length);
        for (var i = 0; i < texts.Length; i++)
        {
            var number = i + 1;
            FindingSeverity? severity = findings
                .Where(f => f.StartLine <= number && number <= Math.Max(f.StartLine, f.EndLine))
                .Select(f => (FindingSeverity?)f.Severity)
                .Max();
            lines.Add(new CodeLine(number, texts[i], severity, annotations.GetValueOrDefault(number, [])));
        }

        return lines;
    }

    /// <summary>官方文件連結只接受絕對的 http／https 網址，其他（例如 javascript:）不產生連結。</summary>
    public static bool IsSafeLink(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp);

    public static string SeverityClass(FindingSeverity? severity) => severity switch
    {
        FindingSeverity.Error => "sev-error",
        FindingSeverity.Warning => "sev-warning",
        FindingSeverity.Info => "sev-info",
        _ => string.Empty,
    };

    public static string SourceLabel(FindingSource source) => source switch
    {
        FindingSource.RoslynConfirmed => "Roslyn 已確認",
        FindingSource.GuidelineSupported => "AI，有官方依據",
        FindingSource.NeedsHumanReview => "需要人工確認",
        _ => source.ToString(),
    };
}
