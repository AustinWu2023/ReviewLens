using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Unicode;

using ReviewLens.Api.Reviews.CreateReview;
using ReviewLens.Api.Reviews.CreateReviewBatch;

namespace ReviewLens.Api.Reviews;

/// <summary>
/// 把 Review 結果轉成給人閱讀的 HTML 報告：摘要、問題清單，以及標出問題的程式碼；多個檔案時每個檔案一節，前面附目錄。
/// 程式碼只在建立 Review 時才有（不保存），因此只在 POST 時提供。
/// </summary>
/// <remarks>
/// 防範 XSS：程式碼、檔名、AI 產生的訊息與建議都是不可信任的內容。
/// <list type="bullet">
/// <item>所有動態內容都經過 <see cref="HtmlEncoder"/>（&lt; &gt; &amp; ' " 一律轉成字元參照），不組合任何未編碼的字串。</item>
/// <item>官方文件連結只接受絕對的 http／https 網址，其他（例如 <c>javascript:</c>）只顯示文字。</item>
/// <item>頁面不含任何 script；<see cref="ContentSecurityPolicy"/> 禁止所有 script，樣式只允許本頁固定的那一段（以雜湊指定）。</item>
/// </list>
/// </remarks>
public static class ReviewHtmlReport
{
    public const string ContentType = "text/html; charset=utf-8";

    /// <summary>不允許 script、外部資源、表單與內嵌框架；樣式只允許 <see cref="Styles"/>。</summary>
    public static readonly string ContentSecurityPolicy =
        $"default-src 'none'; style-src 'sha256-{Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(Styles)))}'; " +
        "base-uri 'none'; form-action 'none'; frame-ancestors 'none'";

    // 中文不轉成字元參照，方便閱讀原始碼；HTML 的特殊字元仍一律編碼。
    private static readonly HtmlEncoder Encoder = HtmlEncoder.Create(UnicodeRanges.All);

    private const string Styles = """
        body { font-family: system-ui, -apple-system, "Segoe UI", "Noto Sans TC", sans-serif; margin: 0; padding: 24px; color: #1f2328; background: #fff; line-height: 1.5; }
        h1 { font-size: 1.4rem; margin: 0 0 8px; word-break: break-all; }
        h2 { font-size: 1.1rem; margin: 28px 0 12px; }
        .meta { color: #59636e; font-size: 0.85rem; margin: 0 0 16px; }
        .meta span { margin-right: 16px; }
        .summary { background: #f6f8fa; border: 1px solid #d1d9e0; border-radius: 6px; padding: 12px 16px; margin: 0; }
        .note { color: #59636e; font-size: 0.85rem; }
        ol.findings { list-style: none; padding: 0; margin: 0; }
        ol.findings > li { border: 1px solid #d1d9e0; border-left-width: 4px; border-radius: 6px; padding: 10px 14px; margin-bottom: 10px; }
        .sev-error { border-left-color: #cf222e !important; }
        .sev-warning { border-left-color: #bf8700 !important; }
        .sev-info { border-left-color: #0969da !important; }
        .badge { display: inline-block; font-size: 0.75rem; font-weight: 600; border-radius: 10px; padding: 0 8px; margin-right: 6px; color: #fff; }
        .badge.sev-error { background: #cf222e; }
        .badge.sev-warning { background: #9a6700; }
        .badge.sev-info { background: #0969da; }
        .badge.source { background: #eaeef2; color: #1f2328; font-weight: 500; }
        .finding-head a { color: inherit; }
        .message { margin: 4px 0; }
        .suggestion { margin: 4px 0; color: #1a7f37; }
        .refs { margin: 4px 0 0; padding-left: 18px; font-size: 0.85rem; }
        table.code { border-collapse: collapse; width: 100%; font-family: ui-monospace, SFMono-Regular, Menlo, Consolas, monospace; font-size: 0.85rem; border: 1px solid #d1d9e0; }
        table.code td { padding: 0 8px; vertical-align: top; }
        td.ln { color: #59636e; text-align: right; user-select: none; width: 1%; white-space: nowrap; border-right: 1px solid #d1d9e0; }
        td.src { white-space: pre-wrap; word-break: break-all; }
        tr.changed td.ln { background: #dafbe1; }
        tr.hit-error td.src { background: #ffebe9; }
        tr.hit-warning td.src { background: #fff8c5; }
        tr.hit-info td.src { background: #ddf4ff; }
        nav.toc ol { padding-left: 20px; margin: 0; }
        nav.toc li { margin: 2px 0; }
        section.file { border-top: 2px solid #d1d9e0; margin-top: 32px; padding-top: 8px; }
        h3 { font-size: 1rem; margin: 20px 0 10px; }
        tr.annotation td { font-family: system-ui, -apple-system, "Segoe UI", "Noto Sans TC", sans-serif; padding: 6px 12px; background: #f6f8fa; border-top: 1px solid #d1d9e0; border-bottom: 1px solid #d1d9e0; }
        """;

    /// <summary>單一檔案的報告。</summary>
    /// <param name="review">Review 結果。</param>
    /// <param name="code">送審的原始碼，用來顯示行號與問題位置。</param>
    /// <param name="changedLines">只審查異動時的異動行；整個檔案審查時為 null。</param>
    public static string Render(ReviewResponse review, string code, IReadOnlyList<ChangedLineRange>? changedLines)
    {
        var html = new StringBuilder();
        AppendDocumentStart(html, "Code Review：" + review.FileName);
        AppendFile(html, new FileReport(review, code, changedLines, IdPrefix: string.Empty), headingLevel: 2, isBatch: false);
        html.Append("</body>\n</html>\n");
        return html.ToString();
    }

    /// <summary>多個檔案的報告：整批摘要與目錄，之後每個檔案一節。行號錨點加上檔案序號（f2-L3），同一頁中不會重複。</summary>
    /// <param name="batch">多檔 Review 的結果。</param>
    /// <param name="files">每個檔案的原始碼與異動行，順序與 <see cref="ReviewBatchResponse.Reviews"/> 相同。</param>
    public static string Render(ReviewBatchResponse batch, IReadOnlyList<(string Code, IReadOnlyList<ChangedLineRange>? ChangedLines)> files)
    {
        if (files.Count != batch.Reviews.Count)
        {
            throw new ArgumentException("files 的數量必須與 Review 數相同。", nameof(files));
        }

        var html = new StringBuilder();
        AppendDocumentStart(html, $"Code Review：{batch.Reviews.Count} 個檔案");

        html.Append("<header>\n<h1>Code Review：").Append(batch.Reviews.Count).Append(" 個檔案</h1>\n")
            .Append("<p class=\"summary\">").Append(Encode(batch.Summary)).Append("</p>\n</header>\n")
            .Append("<nav class=\"toc\">\n<h2>檔案</h2>\n<ol>\n");
        for (var i = 0; i < batch.Reviews.Count; i++)
        {
            var review = batch.Reviews[i];
            html.Append("<li><a href=\"#").Append(FilePrefix(i)).Append("file\">").Append(Encode(review.FileName)).Append("</a>（")
                .Append(review.Findings.Count == 0 ? "沒有問題" : $"{review.Findings.Count} 項問題").Append("）</li>\n");
        }

        html.Append("</ol>\n</nav>\n");

        for (var i = 0; i < batch.Reviews.Count; i++)
        {
            html.Append("<section class=\"file\" id=\"").Append(FilePrefix(i)).Append("file\">\n");
            AppendFile(html, new FileReport(batch.Reviews[i], files[i].Code, files[i].ChangedLines, FilePrefix(i)), headingLevel: 3, isBatch: true);
            html.Append("</section>\n");
        }

        html.Append("</body>\n</html>\n");
        return html.ToString();
    }

    /// <summary>HTML 報告的安全標頭：以 CSP 禁止 script，避免程式碼或 AI 內容被當成 HTML 執行。</summary>
    public static void ApplyHtmlReportHeaders(this IHeaderDictionary headers)
    {
        headers.ContentSecurityPolicy = ContentSecurityPolicy;
        headers.XContentTypeOptions = "nosniff";
        headers["Referrer-Policy"] = "no-referrer";
    }

    /// <summary>一個檔案在報告中需要的資料；IdPrefix 讓多個檔案的錨點不重複（單檔時為空字串）。</summary>
    private sealed record FileReport(ReviewResponse Review, string Code, IReadOnlyList<ChangedLineRange>? ChangedLines, string IdPrefix);

    private static string FilePrefix(int index) => $"f{index + 1}-";

    private static void AppendDocumentStart(StringBuilder html, string title) =>
        html.Append("<!DOCTYPE html>\n<html lang=\"zh-Hant-TW\">\n<head>\n<meta charset=\"utf-8\">\n")
            .Append("<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">\n")
            .Append("<title>").Append(Encode(title)).Append("</title>\n")
            .Append("<style>").Append(Styles).Append("</style>\n</head>\n<body>\n");

    /// <param name="headingLevel">「問題」「程式碼」小節的標題層級；檔案名稱比它高一層。</param>
    private static void AppendFile(StringBuilder html, FileReport file, int headingLevel, bool isBatch)
    {
        var findings = file.Review.Findings.OrderBy(f => f.StartLine).ThenBy(f => f.EndLine).ToList();
        AppendHeader(html, file, headingLevel - 1, isBatch);
        AppendFindings(html, file, findings, headingLevel);
        AppendCode(html, file, findings, headingLevel);
    }

    private static void AppendHeader(StringBuilder html, FileReport file, int headingLevel, bool isBatch)
    {
        var review = file.Review;
        html.Append("<header>\n<h").Append(headingLevel).Append('>').Append(isBatch ? string.Empty : "Code Review：").Append(Encode(review.FileName))
            .Append("</h").Append(headingLevel).Append(">\n<p class=\"meta\">");
        AppendMeta(html, "狀態", review.Status.ToString());
        AppendMeta(html, "目標框架", review.TargetFramework);
        AppendMeta(html, "模型", review.ModelName);
        AppendMeta(html, "完成時間", review.CompletedAt?.ToString("yyyy-MM-dd HH:mm:ss 'UTC'", CultureInfo.InvariantCulture));
        AppendMeta(html, "Review", review.ReviewId.ToString());
        if (file.ChangedLines is not null)
        {
            AppendMeta(html, "只審查異動", string.Join(", ", file.ChangedLines.Select(r => r.Start == r.End ? $"{r.Start}" : $"{r.Start}-{r.End}")));
        }

        html.Append("</p>\n<p class=\"summary\">").Append(Encode(review.Summary)).Append("</p>\n</header>\n");
    }

    private static void AppendMeta(StringBuilder html, string label, string? value)
    {
        if (!string.IsNullOrEmpty(value))
        {
            html.Append("<span>").Append(label).Append("：").Append(Encode(value)).Append("</span>");
        }
    }

    private static void AppendFindings(StringBuilder html, FileReport file, IReadOnlyList<FindingResponse> findings, int headingLevel)
    {
        html.Append("<section>\n<h").Append(headingLevel).Append(">問題（").Append(findings.Count).Append(" 項）</h").Append(headingLevel).Append(">\n");
        if (findings.Count == 0)
        {
            html.Append("<p>沒有發現問題。</p>\n<p class=\"note\">沒有問題只代表規則與模型沒有找到，不代表程式碼一定沒有問題。</p>\n</section>\n");
            return;
        }

        html.Append("<ol class=\"findings\">\n");
        for (var i = 0; i < findings.Count; i++)
        {
            html.Append("<li id=\"").Append(file.IdPrefix).Append('F').Append(i + 1).Append("\" class=\"").Append(SeverityClass(findings[i].Severity)).Append("\">");
            AppendFindingBody(html, findings[i], linkPrefix: file.IdPrefix);
            html.Append("</li>\n");
        }

        html.Append("</ol>\n</section>\n");
    }

    /// <param name="linkPrefix">不為 null 時，行號做成連到程式碼的錨點（#L3 或 #f2-L3）。</param>
    private static void AppendFindingBody(StringBuilder html, FindingResponse finding, string? linkPrefix)
    {
        var lines = finding.StartLine == finding.EndLine ? $"第 {finding.StartLine} 行" : $"第 {finding.StartLine}-{finding.EndLine} 行";

        html.Append("<div class=\"finding-head\"><span class=\"badge ").Append(SeverityClass(finding.Severity)).Append("\">")
            .Append(finding.Severity.ToString()).Append("</span><span class=\"badge source\">").Append(SourceLabel(finding.Source)).Append("</span>");
        if (linkPrefix is not null)
        {
            html.Append("<a href=\"#").Append(linkPrefix).Append('L').Append(finding.StartLine).Append("\">").Append(lines).Append("</a>");
        }
        else
        {
            html.Append(lines);
        }

        if (!string.IsNullOrEmpty(finding.DiagnosticId))
        {
            html.Append(" · ").Append(Encode(finding.DiagnosticId));
        }

        html.Append(" · ").Append(Encode(finding.Category)).Append("</div>\n")
            .Append("<p class=\"message\">").Append(Encode(finding.Message)).Append("</p>\n");

        if (!string.IsNullOrEmpty(finding.Suggestion))
        {
            html.Append("<p class=\"suggestion\">建議：").Append(Encode(finding.Suggestion)).Append("</p>\n");
        }

        if (finding.References.Count > 0)
        {
            html.Append("<ul class=\"refs\">");
            foreach (var reference in finding.References)
            {
                html.Append("<li>");
                AppendReference(html, reference);
                html.Append("</li>");
            }

            html.Append("</ul>\n");
        }
    }

    /// <summary>只有絕對的 http／https 網址才做成連結，避免 <c>javascript:</c>、<c>data:</c> 這類網址。</summary>
    private static void AppendReference(StringBuilder html, FindingReferenceResponse reference)
    {
        if (Uri.TryCreate(reference.Url, UriKind.Absolute, out var url) && (url.Scheme == Uri.UriSchemeHttps || url.Scheme == Uri.UriSchemeHttp))
        {
            html.Append("<a href=\"").Append(Encode(url.AbsoluteUri)).Append("\" rel=\"noopener noreferrer\" target=\"_blank\">")
                .Append(Encode(reference.Title)).Append("</a>");
        }
        else
        {
            html.Append(Encode(reference.Title)).Append("（").Append(Encode(reference.Url)).Append("）");
        }
    }

    private static void AppendCode(StringBuilder html, FileReport file, IReadOnlyList<FindingResponse> findings, int headingLevel)
    {
        var lines = file.Code.Split('\n').Select(line => line.TrimEnd('\r')).ToList();
        var changedLines = file.ChangedLines;

        html.Append("<section>\n<h").Append(headingLevel).Append(">程式碼</h").Append(headingLevel).Append(">\n");
        if (changedLines is not null)
        {
            html.Append("<p class=\"note\">行號標成綠色的是異動的行。</p>\n");
        }

        html.Append("<table class=\"code\">\n");
        for (var number = 1; number <= lines.Count; number++)
        {
            var classes = new List<string>();
            if (changedLines?.Any(r => number >= r.Start && number <= r.End) == true)
            {
                classes.Add("changed");
            }

            var hits = findings.Where(f => number >= f.StartLine && number <= f.EndLine).ToList();
            if (hits.Count > 0)
            {
                classes.Add("hit-" + SeverityName(hits.Max(f => f.Severity)));
            }

            html.Append("<tr id=\"").Append(file.IdPrefix).Append('L').Append(number).Append('"');
            if (classes.Count > 0)
            {
                html.Append(" class=\"").Append(string.Join(' ', classes)).Append('"');
            }

            html.Append("><td class=\"ln\">").Append(number).Append("</td><td class=\"src\">").Append(Encode(lines[number - 1])).Append("</td></tr>\n");

            // 問題顯示在範圍最後一行的下方，像 Pull Request 的行內留言。
            foreach (var finding in findings.Where(f => f.EndLine == number || (number == lines.Count && f.EndLine > lines.Count)))
            {
                html.Append("<tr class=\"annotation\"><td></td><td class=\"").Append(SeverityClass(finding.Severity)).Append("\">");
                AppendFindingBody(html, finding, linkPrefix: null);
                html.Append("</td></tr>\n");
            }
        }

        html.Append("</table>\n</section>\n");
    }

    private static string Encode(string? value) => value is null ? string.Empty : Encoder.Encode(value);

    private static string SeverityName(FindingSeverity severity) => severity switch
    {
        FindingSeverity.Error => "error",
        FindingSeverity.Warning => "warning",
        _ => "info",
    };

    private static string SeverityClass(FindingSeverity severity) => "sev-" + SeverityName(severity);

    private static string SourceLabel(FindingSource source) => source switch
    {
        FindingSource.RoslynConfirmed => "Roslyn 確認",
        FindingSource.GuidelineSupported => "AI・有官方依據",
        FindingSource.NeedsHumanReview => "AI・需要人工確認",
        _ => source.ToString(),
    };
}
