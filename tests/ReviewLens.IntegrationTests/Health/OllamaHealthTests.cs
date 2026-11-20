using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

using ReviewLens.IntegrationTests.TestSupport;

namespace ReviewLens.IntegrationTests.Health;

public sealed class OllamaHealthTests
{
    [Fact]
    public async Task Health_WithoutOllamaBaseUrl_OllamaNotConfigured()
    {
        await using var factory = new ApiFactory();
        var json = await GetHealthAsync(factory, HttpStatusCode.OK);

        Assert.Equal("NotConfigured", OllamaStatus(json));
    }

    [Fact]
    public async Task Health_WithUnreachableOllama_Returns503()
    {
        await using var factory = new UnreachableOllamaApiFactory();
        var json = await GetHealthAsync(factory, HttpStatusCode.ServiceUnavailable);

        Assert.Equal("Unhealthy", json.GetProperty("status").GetString());
        Assert.Equal("Unhealthy", OllamaStatus(json));
    }

    [OllamaFact]
    public async Task Health_WithLocalOllama_IsHealthy_AndReportsModels()
    {
        await using var factory = new LocalOllamaApiFactory();
        var json = await GetHealthAsync(factory, HttpStatusCode.OK);

        var ollama = json.GetProperty("dependencies").GetProperty("Ollama");
        Assert.Equal("Healthy", ollama.GetProperty("status").GetString());
        var data = ollama.GetProperty("data");
        Assert.False(string.IsNullOrWhiteSpace(data.GetProperty("version").GetString()));
        Assert.Equal("bge-m3", data.GetProperty("embeddingModel").GetString());
    }

    [OllamaFact]
    public async Task Health_WithMissingModel_IsDegraded()
    {
        await using var factory = new LocalOllamaApiFactory(chatModel: "reviewlens-missing-model:0b");
        var json = await GetHealthAsync(factory, HttpStatusCode.OK);

        Assert.Equal("Degraded", json.GetProperty("status").GetString());
        var ollama = json.GetProperty("dependencies").GetProperty("Ollama");
        Assert.Equal("Degraded", ollama.GetProperty("status").GetString());
        Assert.Equal("reviewlens-missing-model:0b", ollama.GetProperty("data").GetProperty("missingModels").GetString());
    }

    private static async Task<JsonElement> GetHealthAsync(ApiFactory factory, HttpStatusCode expected)
    {
        var response = await factory.CreateClient().GetAsync("/health");
        Assert.Equal(expected, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static string? OllamaStatus(JsonElement json) =>
        json.GetProperty("dependencies").GetProperty("Ollama").GetProperty("status").GetString();
}
