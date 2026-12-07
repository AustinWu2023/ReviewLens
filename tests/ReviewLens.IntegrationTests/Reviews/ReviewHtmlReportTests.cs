using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using ReviewLens.Api.Reviews;
using ReviewLens.Api.Reviews.CreateReview;

namespace ReviewLens.IntegrationTests.Reviews;

/// <summary>
/// HTML 報告的內容與 XSS 防護：程式碼、檔名、AI 訊息與引用都是不可信任的內容，
/// 必須以字元參照輸出，不能變成標籤、屬性或可執行的連結。
/// </summary>
public sealed partial class ReviewHtmlReportTests
{
    private static readonly string[] Payloads =
    [
        "<script>alert(1)</script>",
        "\"><img src=x onerror=alert(1)>",
        "'><svg onload=alert(1)>",
        "</td></tr></table><script>alert(1)</script>",
        "</style><script>alert(1)</script>",
        "<!-- --><iframe src=//evil.example>",
    ];

    public static TheoryData<string> PayloadData
    {
        get
        {
            var data = new TheoryData<string>();
            foreach (var payload in Payloads)
            {
                data.Add(payload);
            }

            return data;
        }
    }

    [Fact]
    public void Render_ShowsSummaryFindingsAndNumberedCode()
    {
        var code = "public class userService\n{\n    public async void SaveUser() { }\n}";
        var html = ReviewHtmlReport.Render(
            Review(Finding(3, 3, FindingSeverity.Warning, "RL0001", "Method 'SaveUser' is async void", "改為 async Task")),
            code,
            changedLines: null);

        Assert.StartsWith("<!DOCTYPE html>", html);
        Assert.Contains("<title>Code Review：UserService.cs</title>", html);
        Assert.Contains("問題（1 項）", html);
        Assert.Contains("<a href=\"#L3\">第 3 行</a>", html);
        Assert.Contains("建議：改為 async Task", html);

        // 4 行程式碼各一列，第 3 行標成 Warning，問題顯示在第 3 行下方。
        Assert.Equal(4, LineRow().Matches(html).Count);
        Assert.Contains("<tr id=\"L3\" class=\"hit-warning\">", html);
        var line3 = html.IndexOf("<tr id=\"L3\"", StringComparison.Ordinal);
        var annotation = html.IndexOf("<tr class=\"annotation\">", StringComparison.Ordinal);
        var line4 = html.IndexOf("<tr id=\"L4\"", StringComparison.Ordinal);
        Assert.True(line3 < annotation && annotation < line4, "問題應顯示在第 3 行與第 4 行之間");
    }

    [Fact]
    public void Render_WithoutFindings_SaysNoFindingsIsNotAGuarantee()
    {
        var html = ReviewHtmlReport.Render(Review(), "public sealed class A { }", changedLines: null);

        Assert.Contains("問題（0 項）", html);
        Assert.Contains("不代表程式碼一定沒有問題", html);
        Assert.DoesNotContain("<tr class=\"annotation\">", html);
    }

    [Fact]
    public void Render_WithChangedLines_MarksThoseLines()
    {
        var html = ReviewHtmlReport.Render(Review(), "a\nb\nc\nd", [new ChangedLineRange(2, 3)]);

        Assert.Contains("只審查異動：2-3", html);
        Assert.Contains("<tr id=\"L2\" class=\"changed\">", html);
        Assert.Contains("<tr id=\"L3\" class=\"changed\">", html);
        Assert.Contains("<tr id=\"L1\">", html);
        Assert.Contains("<tr id=\"L4\">", html);
    }

    [Fact]
    public void Render_WindowsLineEndings_DoNotLeaveCarriageReturns()
    {
        var html = ReviewHtmlReport.Render(Review(), "a\r\nb\r\n", changedLines: null);

        Assert.Equal(3, LineRow().Matches(html).Count);
        Assert.DoesNotContain("\r", html);
    }

    [Theory]
    [MemberData(nameof(PayloadData))]
    public void Render_EncodesPayloadInCode(string payload)
    {
        var html = ReviewHtmlReport.Render(Review(), $"// {payload}\npublic sealed class A {{ }}", changedLines: null);

        AssertEncoded(html, payload);
    }

    [Theory]
    [MemberData(nameof(PayloadData))]
    public void Render_EncodesPayloadInEveryReviewField(string payload)
    {
        var finding = new FindingResponse(1, 1, FindingSeverity.Error, payload, payload, payload, payload, FindingSource.NeedsHumanReview,
            [new FindingReferenceResponse(payload, "https://learn.microsoft.com/dotnet/", null)]);
        var review = Review(finding) with { FileName = payload, Summary = payload, ModelName = payload, TargetFramework = payload };

        var html = ReviewHtmlReport.Render(review, "public sealed class A { }", changedLines: null);

        AssertEncoded(html, payload);
    }

    [Theory]
    [InlineData("javascript:alert(1)")]
    [InlineData("JaVaScRiPt:alert(1)")]
    [InlineData("data:text/html,<script>alert(1)</script>")]
    [InlineData("vbscript:msgbox(1)")]
    [InlineData("//evil.example/x")]
    [InlineData("/relative/path")]
    public void Render_OnlyLinksAbsoluteHttpUrls(string url)
    {
        var finding = Finding(1, 1, FindingSeverity.Info, "RL2001", "訊息", null) with
        {
            References = [new FindingReferenceResponse("官方文件", url, null)],
        };

        var html = ReviewHtmlReport.Render(Review(finding), "public sealed class A { }", changedLines: null);

        Assert.DoesNotContain("官方文件</a>", html);
        Assert.Contains("官方文件（", html);
        Assert.DoesNotContain("<script", html, StringComparison.OrdinalIgnoreCase);
        Assert.False(HrefWithScheme().IsMatch(html), "不應出現非 http(s) 的連結");
    }

    [Fact]
    public void Render_LinksHttpsReference_WithEncodedAttribute()
    {
        var finding = Finding(1, 1, FindingSeverity.Info, "RL2001", "訊息", null) with
        {
            References = [new FindingReferenceResponse("Coding conventions", "https://learn.microsoft.com/dotnet/csharp/?a=1&b=\"x\"", null)],
        };

        var html = ReviewHtmlReport.Render(Review(finding), "public sealed class A { }", changedLines: null);

        Assert.Contains("href=\"https://learn.microsoft.com/dotnet/csharp/?a=1&amp;b=%22x%22\"", html);
        Assert.Contains("rel=\"noopener noreferrer\"", html);
    }

    [Fact]
    public void ContentSecurityPolicy_ForbidsScripts_AndAllowsOnlyTheRenderedStyle()
    {
        var html = ReviewHtmlReport.Render(Review(), "public sealed class A { }", changedLines: null);
        var style = StyleBlock().Match(html);
        Assert.True(style.Success);

        // 樣式以雜湊指定：修改樣式時雜湊會跟著變，瀏覽器才不會擋掉。
        var hash = Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(style.Groups[1].Value)));
        Assert.Contains($"style-src 'sha256-{hash}'", ReviewHtmlReport.ContentSecurityPolicy);
        Assert.StartsWith("default-src 'none';", ReviewHtmlReport.ContentSecurityPolicy);
        Assert.DoesNotContain("script-src", ReviewHtmlReport.ContentSecurityPolicy);
        Assert.DoesNotContain("unsafe-inline", ReviewHtmlReport.ContentSecurityPolicy);
        Assert.Single(StyleBlock().Matches(html));
        Assert.DoesNotContain("<script", html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(" style=", html, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void RenderBatch_HasTableOfContents_AndUniqueAnchorsPerFile()
    {
        var first = Review(Finding(2, 2, FindingSeverity.Warning, "RL0001", "async void", null)) with { FileName = "A.cs" };
        var second = Review(Finding(2, 2, FindingSeverity.Error, "CS0029", "型別不符", null)) with { FileName = "B.cs", ReviewId = Guid.NewGuid() };
        var batch = new ReviewLens.Api.Reviews.CreateReviewBatch.ReviewBatchResponse("共 2 個檔案。", [first, second]);

        var html = ReviewHtmlReport.Render(batch, [("a\nb\nc", null), ("x\ny", [new ChangedLineRange(2, 2)])]);

        Assert.Contains("<title>Code Review：2 個檔案</title>", html);
        Assert.Contains("<a href=\"#f1-file\">A.cs</a>（1 項問題）", html);
        Assert.Contains("<a href=\"#f2-file\">B.cs</a>（1 項問題）", html);
        Assert.Contains("<a href=\"#f2-L2\">第 2 行</a>", html);
        Assert.Contains("<tr id=\"f2-L2\" class=\"changed hit-error\">", html);

        // 同一頁中的 id 不重複。
        var ids = IdAttribute().Matches(html).Select(m => m.Groups[1].Value).ToList();
        Assert.Equal(ids.Count, ids.Distinct().Count());
        Assert.Equal(5, Regex.Count(html, "<tr id=\"f[12]-L\\d+\""));
    }

    [Theory]
    [MemberData(nameof(PayloadData))]
    public void RenderBatch_EncodesPayloadInEveryFile(string payload)
    {
        var batch = new ReviewLens.Api.Reviews.CreateReviewBatch.ReviewBatchResponse(payload,
        [
            Review() with { FileName = payload },
            Review(new FindingResponse(1, 1, FindingSeverity.Error, payload, payload, payload, payload, FindingSource.NeedsHumanReview, [])) with { FileName = "B.cs" },
        ]);

        var html = ReviewHtmlReport.Render(batch, [($"// {payload}", null), ("class B { }", null)]);

        AssertEncoded(html, payload);
    }

    [Fact]
    public void RenderBatch_WithMismatchedFiles_Throws()
    {
        var batch = new ReviewLens.Api.Reviews.CreateReviewBatch.ReviewBatchResponse("x", [Review()]);

        Assert.Throws<ArgumentException>(() => ReviewHtmlReport.Render(batch, []));
    }

    /// <summary>原始 payload 不出現在輸出中、而是以字元參照出現，且整份文件沒有任何 script、事件屬性或多出來的標籤。</summary>
    private static void AssertEncoded(string html, string payload)
    {
        Assert.DoesNotContain(payload, html);
        Assert.Contains(System.Net.WebUtility.HtmlEncode(payload).Replace("&#39;", "&#x27;", StringComparison.Ordinal), html);
        Assert.DoesNotContain("<script", html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("<img", html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("<svg", html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("<iframe", html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("<!--", html, StringComparison.Ordinal);
        Assert.Single(StyleBlock().Matches(html));
        Assert.Equal(Regex.Count(html, "<table"), Regex.Count(html, "</table>"));
    }

    private static ReviewResponse Review(params FindingResponse[] findings) => new(
        Guid.Parse("358c8479-3e0a-4ffd-b1cb-901d5e6f6938"),
        "UserService.cs",
        "net10.0",
        ReviewStatus.Completed,
        $"Roslyn 分析完成，共 {findings.Length} 項。",
        null,
        new DateTimeOffset(2026, 12, 7, 10, 0, 0, TimeSpan.Zero),
        new DateTimeOffset(2026, 12, 7, 10, 0, 1, TimeSpan.Zero),
        findings);

    private static FindingResponse Finding(int start, int end, FindingSeverity severity, string id, string message, string? suggestion) =>
        new(start, end, severity, "Async", message, suggestion, id, FindingSource.RoslynConfirmed, []);

    [GeneratedRegex("<tr id=\"L\\d+\"")]
    private static partial Regex LineRow();

    [GeneratedRegex(" id=\"([^\"]+)\"")]
    private static partial Regex IdAttribute();

    [GeneratedRegex("<style>(.*?)</style>", RegexOptions.Singleline)]
    private static partial Regex StyleBlock();

    /// <summary>href 的值不是 http(s) 或頁內錨點（#L3）。</summary>
    [GeneratedRegex("href=\"(?!https?://|#)", RegexOptions.IgnoreCase)]
    private static partial Regex HrefWithScheme();
}
