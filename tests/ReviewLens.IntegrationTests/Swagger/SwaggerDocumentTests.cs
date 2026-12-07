using System.Net.Http.Json;
using System.Text.Json;
using ReviewLens.IntegrationTests.TestSupport;

namespace ReviewLens.IntegrationTests.Swagger;

public sealed class SwaggerDocumentTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    [Fact]
    public async Task SwaggerDocument_ListsAllEndpoints()
    {
        var json = await factory.CreateClient().GetFromJsonAsync<JsonElement>("/swagger/v1/swagger.json");
        var paths = json.GetProperty("paths");

        foreach (var path in (string[])["/api/reviews", "/api/reviews/{id}", "/api/knowledge/import", "/api/knowledge/search", "/health"])
        {
            Assert.True(paths.TryGetProperty(path, out _), $"Swagger 缺少 {path}");
        }
    }

    [Fact]
    public async Task OperationIds_AreStableEndpointClassNames()
    {
        var json = await factory.CreateClient().GetFromJsonAsync<JsonElement>("/swagger/v1/swagger.json");

        var operationIds = json.GetProperty("paths").EnumerateObject()
            .SelectMany(path => path.Value.EnumerateObject())
            .Select(operation => operation.Value.GetProperty("operationId").GetString())
            .Order()
            .ToList();

        // operationId 會被用來產生前端 / SDK 的呼叫方法名稱，不應隨命名空間或資料夾改變。
        Assert.Equal(
            ["CreateReviewBatchEndpoint", "CreateReviewEndpoint", "GetReviewEndpoint", "HealthEndpoint", "ImportDocumentEndpoint", "SearchKnowledgeEndpoint"],
            operationIds);
    }
}
