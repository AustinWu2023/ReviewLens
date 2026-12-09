using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

using ReviewLens.IntegrationTests.TestSupport;

namespace ReviewLens.IntegrationTests.Health;

public sealed class HealthTests
{
    [Fact]
    public async Task Health_WithoutConnectionString_IsHealthy_AndPostgresNotConfigured()
    {
        await using var factory = new ApiFactory();
        var response = await factory.CreateClient().GetAsync("/health");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Healthy", json.GetProperty("status").GetString());
        Assert.Equal("NotConfigured", json.GetProperty("dependencies").GetProperty("PostgreSQL").GetProperty("status").GetString());
    }

    [Fact]
    public async Task Health_WithUnreachableDatabase_Returns503()
    {
        await using var factory = new UnreachableDatabaseApiFactory();
        var response = await factory.CreateClient().GetAsync("/health");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Unhealthy", json.GetProperty("status").GetString());
        Assert.Equal("Unhealthy", json.GetProperty("dependencies").GetProperty("PostgreSQL").GetProperty("status").GetString());
    }
}
