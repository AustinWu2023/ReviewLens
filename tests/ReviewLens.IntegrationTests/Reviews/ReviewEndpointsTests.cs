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
    public async Task GetReview_UnknownId_ReturnsNotFound()
    {
        var response = await _client.GetAsync($"/api/reviews/{Guid.NewGuid()}");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }
}
