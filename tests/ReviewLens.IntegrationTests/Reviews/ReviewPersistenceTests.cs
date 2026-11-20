using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ReviewLens.IntegrationTests.TestSupport;

namespace ReviewLens.IntegrationTests.Reviews;

[Collection(PostgresCollection.Name)]
public sealed class ReviewPersistenceTests(PostgresDatabaseFixture database) : IAsyncLifetime
{
    public Task InitializeAsync() => PostgresFactAttribute.Available ? database.ResetAsync() : Task.CompletedTask;

    public Task DisposeAsync() => Task.CompletedTask;

    [PostgresFact]
    public async Task CreatedReview_IsReadableAfterAppRestart()
    {
        string reviewId;
        await using (var first = new PostgresApiFactory())
        {
            var created = await first.CreateClient().PostAsJsonAsync("/api/reviews", new
            {
                fileName = "Persisted.cs",
                code = "public class Persisted\n{\n    public async void save() { }\n}\n",
                targetFramework = "net10.0",
            });
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);
            reviewId = (await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("reviewId").GetString()!;
        }

        // 新的應用程式實例：記憶體中的資料已不存在，只能從資料庫讀回來。
        await using var second = new PostgresApiFactory();
        var response = await second.CreateClient().GetAsync($"/api/reviews/{reviewId}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Persisted.cs", json.GetProperty("fileName").GetString());
        Assert.Equal("net10.0", json.GetProperty("targetFramework").GetString());
        Assert.Equal("Completed", json.GetProperty("status").GetString());

        // Finding 存在 jsonb 欄位，重新讀回時行號、編號與證據等級都要保留。
        var findings = json.GetProperty("findings").EnumerateArray().ToList();
        var asyncVoid = Assert.Single(findings, f => f.GetProperty("diagnosticId").GetString() == "RL0001");
        Assert.Equal(3, asyncVoid.GetProperty("startLine").GetInt32());
        Assert.Equal("Warning", asyncVoid.GetProperty("severity").GetString());
        Assert.Equal("RoslynConfirmed", asyncVoid.GetProperty("source").GetString());
        Assert.Contains(findings, f => f.GetProperty("diagnosticId").GetString() == "RL1003");
    }

    [PostgresFact]
    public async Task GetReview_UnknownId_Returns404()
    {
        await using var factory = new PostgresApiFactory();
        var response = await factory.CreateClient().GetAsync($"/api/reviews/{Guid.NewGuid()}");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }
}
