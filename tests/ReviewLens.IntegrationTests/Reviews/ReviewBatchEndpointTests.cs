using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using ReviewLens.Api.Reviews;
using ReviewLens.IntegrationTests.TestSupport;

namespace ReviewLens.IntegrationTests.Reviews;

/// <summary>POST /api/reviews/batch：多個檔案一起分析，每個檔案各一筆 Review。</summary>
public sealed partial class ReviewBatchEndpointTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private readonly HttpClient _client = factory.CreateClient();

    private const string OrderService = "namespace Shop;\n\npublic sealed class OrderService(IOrderRepository repository)\n{\n    public int PendingCount()\n    {\n        int count = repository.CountPending();\n        return count;\n    }\n}";

    private const string OrderRepository = "namespace Shop;\n\npublic interface IOrderRepository\n{\n    string CountPending();\n}";

    [Fact]
    public async Task Batch_AnalyzesFilesTogether_AndEachReviewCanBeFetched()
    {
        var response = await _client.PostAsJsonAsync("/api/reviews/batch", new
        {
            files = new[]
            {
                new { fileName = "OrderService.cs", code = OrderService },
                new { fileName = "IOrderRepository.cs", code = OrderRepository },
            },
            targetFramework = "net10.0",
        });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        var reviews = json.GetProperty("reviews").EnumerateArray().ToList();
        Assert.Equal(["OrderService.cs", "IOrderRepository.cs"], reviews.Select(r => r.GetProperty("fileName").GetString()));

        // 另一個檔案的回傳型別讓錯誤可以確認（單檔分析時會因缺少參考而略過）。
        var finding = Assert.Single(reviews[0].GetProperty("findings").EnumerateArray());
        Assert.Equal(("CS0029", 7), (finding.GetProperty("diagnosticId").GetString(), finding.GetProperty("startLine").GetInt32()));
        Assert.DoesNotContain("缺少參考", reviews[0].GetProperty("summary").GetString());
        Assert.Empty(reviews[1].GetProperty("findings").EnumerateArray());
        Assert.Equal("共 2 個檔案，1 項問題（Error 1、Warning 0、Info 0），1 個檔案有問題。", json.GetProperty("summary").GetString());

        foreach (var review in reviews)
        {
            var fetched = await _client.GetFromJsonAsync<JsonElement>($"/api/reviews/{review.GetProperty("reviewId").GetString()}");
            Assert.Equal(review.GetProperty("fileName").GetString(), fetched.GetProperty("fileName").GetString());
            Assert.Equal("net10.0", fetched.GetProperty("targetFramework").GetString());
        }
    }

    [Fact]
    public async Task SingleFileEndpoint_StillSkipsTheSameError()
    {
        var response = await _client.PostAsJsonAsync("/api/reviews", new { fileName = "OrderService.cs", code = OrderService });

        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Empty(json.GetProperty("findings").EnumerateArray());
        Assert.Contains("缺少參考", json.GetProperty("summary").GetString());
    }

    [Fact]
    public async Task Batch_WithChangedLines_AppliesThemToThatFileOnly()
    {
        var code = "public class userService\n{\n    public async void SaveUser()\n    {\n        await Task.Delay(100);\n    }\n}";
        var response = await _client.PostAsJsonAsync("/api/reviews/batch", new
        {
            files = new object[]
            {
                new { fileName = "A.cs", code },
                new { fileName = "B.cs", code, changedLines = new[] { new { start = 3, end = 6 } } },
            },
        });

        var reviews = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("reviews").EnumerateArray().ToList();
        Assert.Contains("RL1002", Ids(reviews[0]));
        Assert.DoesNotContain("RL1002", Ids(reviews[1]));
        Assert.Contains("RL0001", Ids(reviews[1]));
    }

    public static TheoryData<string, string> InvalidBatches => new()
    {
        { """{"files":[]}""", "files" },
        { """{}""", "files" },
        { """{"files":[{"fileName":"A.cs","code":"class A {}"},{"fileName":"a.CS","code":"class B {}"}]}""", "files" },
        { """{"files":[{"fileName":"../A.cs","code":"class A {}"}]}""", "files[0].fileName" },
        { """{"files":[{"fileName":"A.txt","code":"class A {}"}]}""", "files[0].fileName" },
        { """{"files":[{"fileName":"A.cs","code":""}]}""", "files[0].code" },
        { """{"files":[{"fileName":"A.cs","code":"class A {}","changedLines":[{"start":1,"end":2}]}]}""", "files[0].changedLines[0].end" },
        { """{"files":[{"fileName":"A.cs","code":"class A {}"}],"targetFramework":"dotnet10"}""", "targetFramework" },
    };

    [Theory]
    [MemberData(nameof(InvalidBatches))]
    public async Task Batch_WithInvalidInput_Returns400(string body, string field)
    {
        var response = await _client.PostAsync("/api/reviews/batch", new StringContent(body, System.Text.Encoding.UTF8, "application/json"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        var fields = json.GetProperty("errors").EnumerateArray().Select(e => e.GetProperty("name").GetString()).ToList();
        Assert.Contains(field, fields);
    }

    [Fact]
    public async Task Batch_OverFileAndLengthLimits_Returns400()
    {
        var tooMany = Enumerable.Range(1, 21).Select(i => new { fileName = $"F{i}.cs", code = $"class F{i} {{ }}" }).ToArray();
        var tooLong = Enumerable.Range(1, 4).Select(i => new { fileName = $"F{i}.cs", code = "// " + new string('x', 90_000) }).ToArray();

        var many = await _client.PostAsJsonAsync("/api/reviews/batch", new { files = tooMany });
        var longer = await _client.PostAsJsonAsync("/api/reviews/batch", new { files = tooLong });

        Assert.Equal(HttpStatusCode.BadRequest, many.StatusCode);
        Assert.Contains("最多 20 個檔案", await many.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.BadRequest, longer.StatusCode);
        Assert.Contains("300,000", await longer.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Batch_WithDebug_WhenAllowed_ReturnsTracePerFile()
    {
        await using var debugFactory = new DebugApiFactory();

        var response = await debugFactory.CreateClient().PostAsJsonAsync("/api/reviews/batch?debug=true", new
        {
            files = new[] { new { fileName = "A.cs", code = "public class a { }" }, new { fileName = "B.cs", code = "public class B { }" } },
        });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var reviews = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("reviews").EnumerateArray();
        Assert.All(reviews, r => Assert.False(r.GetProperty("debug").GetProperty("adviceRequested").GetBoolean()));
    }

    [Fact]
    public async Task Batch_WithDebug_WhenNotAllowed_Returns400()
    {
        var response = await _client.PostAsJsonAsync("/api/reviews/batch?debug=true", new { files = new[] { new { fileName = "A.cs", code = "class A { }" } } });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Batch_WithHtmlFormat_ReturnsOneReportWithSecurityHeaders()
    {
        var response = await _client.PostAsJsonAsync("/api/reviews/batch?format=html", new
        {
            files = new[]
            {
                new { fileName = "OrderService.cs", code = OrderService },
                new { fileName = "IOrderRepository.cs", code = OrderRepository },
                new { fileName = "<img src=x onerror=alert(1)>.cs", code = "// <script>alert(1)</script>\npublic sealed class A { }" },
            },
        });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/html", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal(ReviewHtmlReport.ContentSecurityPolicy, string.Join(", ", response.Headers.GetValues("Content-Security-Policy")));
        Assert.Equal("nosniff", string.Join(", ", response.Headers.GetValues("X-Content-Type-Options")));

        var html = await response.Content.ReadAsStringAsync();
        Assert.Contains("Code Review：3 個檔案", html);
        Assert.Contains("<tr id=\"f1-L7\" class=\"hit-error\">", html);
        Assert.DoesNotContain("<script", html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("<img", html, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("&lt;img src=x onerror=alert(1)&gt;.cs", html);
    }

    private static List<string?> Ids(JsonElement review) =>
        review.GetProperty("findings").EnumerateArray().Select(f => f.GetProperty("diagnosticId").GetString()).ToList();
}
