using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ReviewLens.IntegrationTests.TestSupport;

namespace ReviewLens.IntegrationTests.Reviews;

public sealed class ReviewEndpointsTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private readonly HttpClient _client = factory.CreateClient();

    [Fact]
    public async Task CreateReview_ThenGet_ReturnsSameReview()
    {
        var create = await _client.PostAsJsonAsync("/api/reviews", new
        {
            fileName = "UserService.cs",
            code = "public class userService { public async void SaveUser() {} }",
            targetFramework = "net10.0",
        });

        Assert.Equal(HttpStatusCode.Created, create.StatusCode);
        var created = await create.Content.ReadFromJsonAsync<JsonElement>();
        var id = created.GetProperty("reviewId").GetString();
        Assert.Equal("Completed", created.GetProperty("status").GetString());
        var findings = created.GetProperty("findings").EnumerateArray().ToList();
        Assert.Contains(findings, f => f.GetProperty("diagnosticId").GetString() == "RL0001");
        Assert.Contains(findings, f => f.GetProperty("diagnosticId").GetString() == "RL1002");
        Assert.All(findings, f => Assert.Equal("RoslynConfirmed", f.GetProperty("source").GetString()));
        Assert.EndsWith($"/api/reviews/{id}", create.Headers.Location?.ToString());

        var fetched = await _client.GetFromJsonAsync<JsonElement>($"/api/reviews/{id}");
        Assert.Equal("UserService.cs", fetched.GetProperty("fileName").GetString());
    }

    [Fact]
    public async Task CreateReview_WithInvalidInput_ReturnsProblemDetails()
    {
        var response = await _client.PostAsJsonAsync("/api/reviews", new { fileName = "../evil.txt", code = "" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        var fields = json.GetProperty("errors").EnumerateArray().Select(e => e.GetProperty("name").GetString()).ToList();
        Assert.Contains("fileName", fields);
        Assert.Contains("code", fields);
    }

    [Fact]
    public async Task CreateReview_CleanCode_HasNoFindings()
    {
        var response = await _client.PostAsJsonAsync("/api/reviews", new
        {
            fileName = "Clean.cs",
            code = "public sealed class Calculator\n{\n    public int Add(int left, int right) => left + right;\n}\n",
        });

        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Completed", json.GetProperty("status").GetString());
        Assert.Empty(json.GetProperty("findings").EnumerateArray());
        Assert.StartsWith("Roslyn 分析完成，沒有發現問題。", json.GetProperty("summary").GetString());
    }

    [Fact]
    public async Task CreateReview_WithChangedLines_OnlyReportsFindingsOnThoseLines()
    {
        // 第 1 行有 RL1002（類別名稱），第 3 行有 RL0001（async void）；只有第 3～6 行異動。
        var response = await _client.PostAsJsonAsync("/api/reviews", new
        {
            fileName = "UserService.cs",
            code = "public class userService\n{\n    public async void SaveUser()\n    {\n        await Task.Delay(100);\n    }\n}",
            changedLines = new[] { new { start = 3, end = 6 } },
        });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        var ids = json.GetProperty("findings").EnumerateArray().Select(f => f.GetProperty("diagnosticId").GetString()).ToList();
        Assert.Contains("RL0001", ids);
        Assert.DoesNotContain("RL1002", ids);
        Assert.Contains("只審查異動的 4 行（1 段）", json.GetProperty("summary").GetString());
    }

    [Theory]
    [InlineData("[]", "changedLines")]
    [InlineData("""[{"start":0,"end":1}]""", "changedLines[0].start")]
    [InlineData("""[{"start":3,"end":2}]""", "changedLines[0].end")]
    [InlineData("""[{"start":1,"end":4}]""", "changedLines[0].end")]
    public async Task CreateReview_WithInvalidChangedLines_Returns400(string changedLines, string field)
    {
        var body = $$"""{"fileName":"A.cs","code":"class A\n{\n}","changedLines":{{changedLines}}}""";

        var response = await _client.PostAsync("/api/reviews", new StringContent(body, System.Text.Encoding.UTF8, "application/json"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        var fields = json.GetProperty("errors").EnumerateArray().Select(e => e.GetProperty("name").GetString()).ToList();
        Assert.Contains(field, fields);
    }

    [Fact]
    public async Task CreateReview_WithoutDebug_HasNoDebugProperty()
    {
        var response = await _client.PostAsJsonAsync("/api/reviews", new { fileName = "A.cs", code = "public class A { }" });

        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.False(json.TryGetProperty("debug", out _));
    }

    [Fact]
    public async Task CreateReview_WithDebug_WhenNotAllowed_Returns400()
    {
        var response = await _client.PostAsJsonAsync("/api/reviews?debug=true", new { fileName = "A.cs", code = "public class A { }" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("debug", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task CreateReview_WithDebug_WhenAllowed_ReturnsTrace()
    {
        await using var debugFactory = new DebugApiFactory();

        var response = await debugFactory.CreateClient().PostAsJsonAsync("/api/reviews?debug=true", new { fileName = "A.cs", code = "public class a { }" });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var debug = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("debug");
        Assert.False(debug.GetProperty("adviceRequested").GetBoolean()); // 測試環境沒有設定 LLM
        Assert.Empty(debug.GetProperty("evidence").EnumerateArray());
    }

    [Fact]
    public async Task GetReview_UnknownId_ReturnsNotFound()
    {
        var response = await _client.GetAsync($"/api/reviews/{Guid.NewGuid()}");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }
}
