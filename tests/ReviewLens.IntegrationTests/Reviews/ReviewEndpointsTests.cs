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
    public async Task CreateReview_ControllerInputFlowingIntoSqlAndFilePaths_ReportsInjectionRules()
    {
        var response = await _client.PostAsJsonAsync("/api/reviews", new
        {
            fileName = "UsersController.cs",
            code = """
                using System.Data.Common;
                using Microsoft.AspNetCore.Mvc;

                [ApiController]
                [Route("api/users")]
                public sealed class UsersController(DbConnection connection) : ControllerBase
                {
                    [HttpGet]
                    public IActionResult Find(string name)
                    {
                        using DbCommand command = connection.CreateCommand();
                        command.CommandText = "SELECT * FROM Users WHERE Name = '" + name + "'";
                        return Ok(command.ExecuteScalar());
                    }

                    [HttpGet("avatar")]
                    public IActionResult Avatar(string fileName) => Ok(System.IO.File.ReadAllBytes("/data/avatars/" + fileName));
                }
                """,
        });

        var findings = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("findings").EnumerateArray()
            .Select(f => $"{f.GetProperty("diagnosticId").GetString()}:{f.GetProperty("startLine").GetInt32()}")
            .ToList();

        // CA3001／CA3003 以資料流追蹤 Controller 的參數；注入類漏洞的那一行不建議改用字串插值（RL2007）。
        Assert.Contains("CA2100:12", findings);
        Assert.Contains("CA3001:12", findings);
        Assert.Contains("CA3003:17", findings);
        Assert.DoesNotContain("RL2007:12", findings);
        Assert.DoesNotContain("RL2007:17", findings);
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

    [Theory]
    [InlineData("html")]
    [InlineData("Html")]
    public async Task CreateReview_WithHtmlFormat_ReturnsReportWithSecurityHeaders(string format)
    {
        var response = await _client.PostAsJsonAsync($"/api/reviews?format={format}", new
        {
            fileName = "UserService.cs",
            code = "public class userService\n{\n    public async void SaveUser()\n    {\n        await Task.Delay(100);\n    }\n}",
        });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal("text/html", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal("utf-8", response.Content.Headers.ContentType?.CharSet);
        Assert.Equal(ReviewLens.Api.Reviews.CreateReview.ReviewHtmlReport.ContentSecurityPolicy, Header(response, "Content-Security-Policy"));
        Assert.Equal("nosniff", Header(response, "X-Content-Type-Options"));
        Assert.Matches("/api/reviews/[0-9a-f-]{36}$", response.Headers.Location?.ToString());

        var html = await response.Content.ReadAsStringAsync();
        Assert.StartsWith("<!DOCTYPE html>", html);
        Assert.Contains("RL0001", html);
        Assert.Contains("RL1002", html);
        Assert.Contains("<tr id=\"L3\" class=\"hit-warning\">", html);

        // 報告與 JSON 是同一筆 Review，之後仍可用 GET 取得 JSON。
        var fetched = await _client.GetFromJsonAsync<JsonElement>(response.Headers.Location!.ToString());
        Assert.Equal("UserService.cs", fetched.GetProperty("fileName").GetString());
    }

    [Fact]
    public async Task CreateReview_WithHtmlFormat_EncodesMaliciousFileNameAndCode()
    {
        // 檔名驗證只擋路徑與副檔名，不擋 HTML 字元，因此報告必須自己編碼。
        var response = await _client.PostAsJsonAsync("/api/reviews?format=html", new
        {
            fileName = "<img src=x onerror=alert(1)>.cs",
            code = "// </td></tr><script>alert(document.cookie)</script>\npublic sealed class A { }\n",
        });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var html = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("<script", html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("<img", html, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("&lt;img src=x onerror=alert(1)&gt;.cs", html);
        Assert.Contains("&lt;/td&gt;&lt;/tr&gt;&lt;script&gt;alert(document.cookie)&lt;/script&gt;", html);
    }

    [Fact]
    public async Task CreateReview_WithHtmlFormatAndChangedLines_MarksChangedLines()
    {
        var response = await _client.PostAsJsonAsync("/api/reviews?format=html", new
        {
            fileName = "UserService.cs",
            code = "public class userService\n{\n    public async void SaveUser()\n    {\n        await Task.Delay(100);\n    }\n}",
            changedLines = new[] { new { start = 3, end = 6 } },
        });

        var html = await response.Content.ReadAsStringAsync();
        Assert.Contains("只審查異動：3-6", html);
        Assert.Contains("<tr id=\"L3\" class=\"changed hit-warning\">", html);
        Assert.DoesNotContain("RL1002", html);
    }

    [Fact]
    public async Task CreateReview_WithHtmlFormatAndDebug_Returns400()
    {
        await using var debugFactory = new DebugApiFactory();

        var response = await debugFactory.CreateClient().PostAsJsonAsync("/api/reviews?format=html&debug=true", new { fileName = "A.cs", code = "public class A { }" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("debug 只支援 JSON 格式", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task CreateReview_WithUnknownFormat_Returns400()
    {
        var response = await _client.PostAsJsonAsync("/api/reviews?format=xml", new { fileName = "A.cs", code = "public class A { }" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task CreateReview_WithoutFormat_StillReturnsJson()
    {
        var response = await _client.PostAsJsonAsync("/api/reviews", new { fileName = "A.cs", code = "public class A { }" });

        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
        Assert.False(response.Headers.Contains("Content-Security-Policy"));
    }

    private static string? Header(HttpResponseMessage response, string name) =>
        response.Headers.TryGetValues(name, out var values) || response.Content.Headers.TryGetValues(name, out values)
            ? string.Join(", ", values)
            : null;

    [Fact]
    public async Task GetReview_UnknownId_ReturnsNotFound()
    {
        var response = await _client.GetAsync($"/api/reviews/{Guid.NewGuid()}");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }
}
