using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;

namespace ReviewLens.IntegrationTests;

public sealed class ApiTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly HttpClient _client = factory.CreateClient();

    [Fact]
    public async Task Health_ReturnsHealthy()
    {
        var json = await _client.GetFromJsonAsync<JsonElement>("/health");

        Assert.Equal("Healthy", json.GetProperty("status").GetString());
    }

    [Fact]
    public async Task SwaggerDocument_ListsAllEndpoints()
    {
        var json = await _client.GetFromJsonAsync<JsonElement>("/swagger/v1/swagger.json");
        var paths = json.GetProperty("paths");

        foreach (var path in (string[])["/api/reviews", "/api/reviews/{id}", "/api/knowledge/import", "/api/knowledge/search", "/health"])
        {
            Assert.True(paths.TryGetProperty(path, out _), $"Swagger 缺少 {path}");
        }
    }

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
        Assert.Equal("Pending", created.GetProperty("status").GetString());
        Assert.Equal(0, created.GetProperty("findings").GetArrayLength());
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
    public async Task GetReview_UnknownId_ReturnsNotFound()
    {
        var response = await _client.GetAsync($"/api/reviews/{Guid.NewGuid()}");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task ImportDocument_ThenSearch_FindsChunk_AndReimportIsUnchanged()
    {
        var sourceUrl = $"https://learn.microsoft.com/test/{Guid.NewGuid()}";
        var document = new
        {
            title = "Async Guidelines",
            sourceUrl,
            content = "# Async\n\n## Async void\n\nAvoid async void methods except for event handlers.\n\n## Naming\n\nUse PascalCase for type names.",
        };

        var first = await (await _client.PostAsJsonAsync("/api/knowledge/import", document)).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Imported", first.GetProperty("outcome").GetString());
        Assert.Equal(2, first.GetProperty("chunkCount").GetInt32());

        var second = await (await _client.PostAsJsonAsync("/api/knowledge/import", document)).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Unchanged", second.GetProperty("outcome").GetString());
        Assert.Equal(first.GetProperty("documentId").GetString(), second.GetProperty("documentId").GetString());

        var search = await _client.GetFromJsonAsync<JsonElement>("/api/knowledge/search?query=async%20void%20event%20handlers&topK=1");
        var top = search.GetProperty("results")[0];
        Assert.Equal("Async void", top.GetProperty("heading").GetString());
        Assert.Equal(sourceUrl, top.GetProperty("sourceUrl").GetString());
    }

    [Fact]
    public async Task Search_WithInvalidTopK_ReturnsBadRequest()
    {
        var response = await _client.GetAsync("/api/knowledge/search?query=test&topK=99");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }
}
