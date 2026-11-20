using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ReviewLens.IntegrationTests.TestSupport;

namespace ReviewLens.IntegrationTests.Knowledge;

public sealed class KnowledgeEndpointsTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private readonly HttpClient _client = factory.CreateClient();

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
        Assert.Equal("InMemoryKeyword", search.GetProperty("retrievalMode").GetString());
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
