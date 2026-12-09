using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ReviewLens.IntegrationTests.TestSupport;

namespace ReviewLens.IntegrationTests.Knowledge;

public sealed class KnowledgeEndpointsTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private readonly HttpClient _client = factory.CreateClient();

    private const string SourcePath = "docs/csharp/asynchronous-programming/async-scenarios.md";
    private const string SourceUrl = "https://learn.microsoft.com/dotnet/csharp/asynchronous-programming/async-scenarios";

    [Fact]
    public async Task ImportDocument_ThenSearch_FindsChunk_AndReimportIsUnchanged()
    {
        var document = Document();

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
        Assert.Equal(SourceUrl, top.GetProperty("sourceUrl").GetString());
    }

    [Theory]
    [InlineData("entity-framework/core/performance/efficient-querying.md", "https://learn.microsoft.com/ef/core/performance/efficient-querying")]
    [InlineData("aspnetcore/mvc/security/authorization/simple.md", "https://learn.microsoft.com/aspnet/core/mvc/security/authorization/simple")]
    public async Task ImportDocument_FromOtherOfficialRepositories_IsAccepted(string sourcePath, string sourceUrl)
    {
        // 內容與其他測試不同，避免影響共用知識庫中的檢索結果。
        var response = await _client.PostAsJsonAsync("/api/knowledge/import", new
        {
            title = "Other repository",
            sourceUrl,
            content = $"# Other repository\n\n## Section\n\nDocument imported from {sourcePath}.",
            sourcePath,
            sourceRevision = "2e943ce2b1e5ac26e24adde04827d22f2fe7885d",
        });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task ImportDocument_PathNotInWhitelist_Returns400()
    {
        var response = await _client.PostAsJsonAsync("/api/knowledge/import", Document(sourcePath: "docs/not-in-whitelist.md"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Contains("白名單", json.GetRawText());
        Assert.Contains("sourcePath", json.GetRawText());
    }

    [Fact]
    public async Task ImportDocument_UrlDifferentFromWhitelist_Returns400()
    {
        var response = await _client.PostAsJsonAsync("/api/knowledge/import", Document(sourceUrl: "https://example.com/async"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("sourceUrl", await response.Content.ReadAsStringAsync());
    }

    [Theory]
    [InlineData("sourcePath")]
    [InlineData("sourceRevision")]
    public async Task ImportDocument_WithoutSourcePathOrRevision_Returns400(string missing)
    {
        var document = new Dictionary<string, string>
        {
            ["title"] = "Async",
            ["sourceUrl"] = SourceUrl,
            ["content"] = "# Async\n\n## Async void\n\nAvoid async void.",
            ["sourcePath"] = SourcePath,
            ["sourceRevision"] = "abc",
        };
        document.Remove(missing);

        var response = await _client.PostAsJsonAsync("/api/knowledge/import", document);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    private static object Document(string sourcePath = SourcePath, string sourceUrl = SourceUrl) => new
    {
        title = "Async Guidelines",
        sourceUrl,
        content = "# Async\n\n## Async void\n\nAvoid async void methods except for event handlers.\n\n## Naming\n\nUse PascalCase for type names.",
        sourcePath,
        sourceRevision = "8d8e9f14169b9095e87ef443889c4b66b158e94e",
    };

    [Theory]
    [InlineData("Vector")]
    [InlineData("Hybrid")]
    public async Task Search_InMemoryWithVectorOrHybridMode_Returns400(string mode)
    {
        var response = await _client.GetAsync($"/api/knowledge/search?query=async&mode={mode}");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("InMemoryKeyword", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Search_InMemoryWithKeywordMode_ReturnsInMemoryKeyword()
    {
        var json = await _client.GetFromJsonAsync<JsonElement>("/api/knowledge/search?query=async&mode=Keyword");

        Assert.Equal("InMemoryKeyword", json.GetProperty("retrievalMode").GetString());
    }

    [Fact]
    public async Task Search_WithUnknownMode_Returns400()
    {
        var response = await _client.GetAsync("/api/knowledge/search?query=async&mode=Magic");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Search_WithSourcePath_OnlySearchesThoseDocuments()
    {
        const string namingPath = "docs/standard/design-guidelines/naming-guidelines.md";
        await _client.PostAsJsonAsync("/api/knowledge/import", Document());
        await _client.PostAsJsonAsync("/api/knowledge/import", new
        {
            title = "Naming Guidelines",
            sourceUrl = "https://learn.microsoft.com/dotnet/standard/design-guidelines/naming-guidelines",
            content = "# Naming Guidelines\n\n## Overview\n\nUse PascalCase for type names and public members.",
            sourcePath = namingPath,
            sourceRevision = "8d8e9f14169b9095e87ef443889c4b66b158e94e",
        });

        var all = await _client.GetFromJsonAsync<JsonElement>("/api/knowledge/search?query=PascalCase&topK=10");
        var filtered = await _client.GetFromJsonAsync<JsonElement>(
            $"/api/knowledge/search?query=PascalCase&topK=10&sourcePath={Uri.EscapeDataString(namingPath)}");

        Assert.Equal(2, SourceUrls(all).Distinct().Count());
        Assert.Equal(
            ["https://learn.microsoft.com/dotnet/standard/design-guidelines/naming-guidelines"],
            SourceUrls(filtered).Distinct());
    }

    [Fact]
    public async Task Search_WithTooManySourcePaths_Returns400()
    {
        var paths = string.Concat(Enumerable.Range(1, 21).Select(i => $"&sourcePath=docs/{i}.md"));

        var response = await _client.GetAsync($"/api/knowledge/search?query=async{paths}");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("sourcePath", await response.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Search_WithMetadataFilters_ReturnsMatchingChunksWithMetadata()
    {
        await _client.PostAsJsonAsync("/api/knowledge/import", new
        {
            title = "Names of Classes, Structs, and Interfaces",
            sourceUrl = "https://learn.microsoft.com/dotnet/standard/design-guidelines/names-of-classes-structs-and-interfaces",
            content = "# Names\n\n## Classes\n\n✔️ DO name classes with nouns.\n\n❌ DO NOT give class names a prefix.",
            sourcePath = "docs/standard/design-guidelines/names-of-classes-structs-and-interfaces.md",
            sourceRevision = "8d8e9f14169b9095e87ef443889c4b66b158e94e",
        });

        var search = await _client.GetFromJsonAsync<JsonElement>(
            "/api/knowledge/search?query=class%20names%20nouns%20prefix&topK=10&category=naming&kind=DesignGuideline&strength=DoNot");

        var result = Assert.Single(search.GetProperty("results").EnumerateArray());
        Assert.Equal("❌ DO NOT give class names a prefix.", result.GetProperty("content").GetString());
        Assert.Equal("Naming", result.GetProperty("category").GetString());
        Assert.Equal("DesignGuideline", result.GetProperty("kind").GetString());
        Assert.Equal("DoNot", result.GetProperty("strength").GetString());

        var analyzerRules = await _client.GetFromJsonAsync<JsonElement>("/api/knowledge/search?query=class%20names&kind=AnalyzerRule");
        Assert.Empty(analyzerRules.GetProperty("results").EnumerateArray());
    }

    [Theory]
    [InlineData("ruleId=CA20", "ruleId")]
    [InlineData("targetFramework=net48", "targetFramework")]
    [InlineData("kind=Unknown", "kind")]
    [InlineData("strength=Must", "strength")]
    public async Task Search_WithInvalidMetadataFilter_Returns400(string parameter, string field)
    {
        var response = await _client.GetAsync($"/api/knowledge/search?query=async&{parameter}");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains(field, await response.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task ImportDocument_WithKindInconsistentWithRuleId_Returns400()
    {
        var response = await _client.PostAsJsonAsync("/api/knowledge/import", new
        {
            title = "CA2007",
            sourceUrl = "https://learn.microsoft.com/dotnet/fundamentals/code-analysis/quality-rules/ca2007",
            content = "# CA2007\n\n## Cause\n\nAn asynchronous method awaits a Task directly.",
            sourcePath = "docs/fundamentals/code-analysis/quality-rules/ca2007.md",
            sourceRevision = "8d8e9f14169b9095e87ef443889c4b66b158e94e",
            kind = "CodingStyle",
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("kind", await response.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);
    }

    private static IEnumerable<string?> SourceUrls(JsonElement search) =>
        search.GetProperty("results").EnumerateArray().Select(r => r.GetProperty("sourceUrl").GetString());

    [Fact]
    public async Task Search_WithInvalidTopK_ReturnsBadRequest()
    {
        var response = await _client.GetAsync("/api/knowledge/search?query=test&topK=99");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }
}
