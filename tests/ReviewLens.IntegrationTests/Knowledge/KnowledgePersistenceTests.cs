using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Pgvector;
using ReviewLens.IntegrationTests.TestSupport;

namespace ReviewLens.IntegrationTests.Knowledge;

[Collection(PostgresCollection.Name)]
public sealed class KnowledgePersistenceTests(PostgresDatabaseFixture database) : IAsyncLifetime
{
    private const string SourcePath = "docs/csharp/asynchronous-programming/async-scenarios.md";

    private const string Markdown = """
        # Asynchronous programming

        ## Avoid async void

        Async void methods should only be used for event handlers because exceptions cannot be caught by the caller.

        ## Naming conventions

        Use PascalCase for public members and camelCase for method parameters.
        """;

    public Task InitializeAsync() => PostgresFactAttribute.Available ? database.ResetAsync() : Task.CompletedTask;

    public Task DisposeAsync() => Task.CompletedTask;

    [PostgresFact]
    public async Task Import_StoresChunksWithEmbeddings()
    {
        await using var factory = new PostgresApiFactory();
        var result = await ImportAsync(factory.CreateClient(), "rev-1", Markdown);

        Assert.Equal("Imported", result.GetProperty("outcome").GetString());

        await using var db = PostgresDatabaseFixture.CreateDbContext();
        var chunks = await db.KnowledgeChunks
            .Select(c => new
            {
                c.Heading,
                Embedding = EF.Property<Vector?>(c, "Embedding"),
                Model = EF.Property<string?>(c, "EmbeddingModel"),
            })
            .ToListAsync();

        Assert.Equal(result.GetProperty("chunkCount").GetInt32(), chunks.Count);
        Assert.All(chunks, c =>
        {
            Assert.Equal(1024, c.Embedding!.ToArray().Length);
            Assert.Equal(FakeTextEmbedder.Model, c.Model);
        });
    }

    [PostgresFact]
    public async Task Reimport_SamePathWithNewRevision_ReplacesOldDocument()
    {
        await using var factory = new PostgresApiFactory();
        var client = factory.CreateClient();

        var first = await ImportAsync(client, "rev-1", Markdown);
        var updated = await ImportAsync(client, "rev-2", Markdown + "\n\nUpdated paragraph.");
        var again = await ImportAsync(client, "rev-2", Markdown + "\n\nUpdated paragraph.");

        Assert.Equal("Imported", first.GetProperty("outcome").GetString());
        Assert.Equal("Updated", updated.GetProperty("outcome").GetString());
        Assert.Equal("Unchanged", again.GetProperty("outcome").GetString());

        await using var db = PostgresDatabaseFixture.CreateDbContext();
        var documents = await db.KnowledgeDocuments.Include(d => d.Chunks).ToListAsync();
        var document = Assert.Single(documents);
        Assert.Equal("rev-2", document.SourceRevision);
        Assert.Equal(updated.GetProperty("documentId").GetGuid(), document.Id.Value);
        Assert.Equal(await db.KnowledgeChunks.CountAsync(), document.Chunks.Count); // 舊版的切塊也一起刪除
    }

    [PostgresFact]
    public async Task Search_DefaultsToVector_AndRanksMostRelevantChunkFirst()
    {
        await using var factory = new PostgresApiFactory();
        var client = factory.CreateClient();
        await ImportAsync(client, "rev-1", Markdown);

        var response = await client.GetAsync("/api/knowledge/search?query=async%20void%20event%20handlers%20exceptions&topK=5");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Vector", json.GetProperty("retrievalMode").GetString());
        var results = json.GetProperty("results").EnumerateArray().ToList();
        Assert.Equal(2, results.Count);
        Assert.Equal("Avoid async void", results[0].GetProperty("heading").GetString());
        Assert.True(results[0].GetProperty("score").GetDouble() > results[1].GetProperty("score").GetDouble());
    }

    [PostgresFact]
    public async Task Search_KeywordMode_UsesFullTextSearch()
    {
        await using var factory = new PostgresApiFactory();
        var client = factory.CreateClient();
        await ImportAsync(client, "rev-1", Markdown);

        var json = await client.GetFromJsonAsync<JsonElement>("/api/knowledge/search?query=PascalCase%20%E5%91%BD%E5%90%8D&mode=Keyword");

        Assert.Equal("Keyword", json.GetProperty("retrievalMode").GetString());
        var result = Assert.Single(json.GetProperty("results").EnumerateArray());
        Assert.Equal("Naming conventions", result.GetProperty("heading").GetString());
    }

    [PostgresFact]
    public async Task Search_KeywordMode_BreaksTiesByDocumentAndChunkOrder()
    {
        // 8 個內容相同的片段分數相同；同分時要依文件中的順序排列，不能依隨機產生的片段 Id，
        // 否則重新匯入（例如全新環境）後排名會改變，檢索評估無法重現。
        var sections = Enumerable.Range(1, 8).Select(i => $"## Part {i}\n\nCall Dispose before the object goes out of scope.");
        await using var factory = new PostgresApiFactory();
        var client = factory.CreateClient();
        await ImportAsync(client, "rev-1", "# Disposal\n\n" + string.Join("\n\n", sections));

        // 只指定一份文件，才不受「同一份文件最多 2 個片段」的限制。
        var json = await client.GetFromJsonAsync<JsonElement>($"/api/knowledge/search?query=Dispose&mode=Keyword&topK=8&sourcePath={SourcePath}");

        var results = json.GetProperty("results").EnumerateArray().ToList();
        Assert.Single(results.Select(r => r.GetProperty("score").GetDouble()).Distinct());
        Assert.Equal(
            Enumerable.Range(1, 8).Select(i => $"Part {i}"),
            results.Select(r => r.GetProperty("heading").GetString()));
    }

    [PostgresFact]
    public async Task Search_WithoutSingleDocumentFilter_ReturnsAtMostTwoChunksPerDocument()
    {
        var sections = Enumerable.Range(1, 8).Select(i => $"## Part {i}\n\nCall Dispose before the object goes out of scope.");
        await using var factory = new PostgresApiFactory();
        var client = factory.CreateClient();
        await ImportAsync(client, "rev-1", "# Disposal\n\n" + string.Join("\n\n", sections));

        foreach (var mode in new[] { "Keyword", "Vector", "Hybrid" })
        {
            var json = await client.GetFromJsonAsync<JsonElement>($"/api/knowledge/search?query=Dispose&mode={mode}&topK=8");

            Assert.Equal(2, json.GetProperty("results").GetArrayLength());
        }

        // Keyword 模式同分，依文件中的順序取前 2 個。
        var keyword = await client.GetFromJsonAsync<JsonElement>("/api/knowledge/search?query=Dispose&mode=Keyword&topK=8");
        Assert.Equal(["Part 1", "Part 2"], keyword.GetProperty("results").EnumerateArray().Select(r => r.GetProperty("heading").GetString()));
    }

    [PostgresFact]
    public async Task Search_HybridMode_FusesVectorAndKeywordResults()
    {
        await using var factory = new PostgresApiFactory();
        var client = factory.CreateClient();
        await ImportAsync(client, "rev-1", Markdown);

        var json = await client.GetFromJsonAsync<JsonElement>("/api/knowledge/search?query=async%20void%20exceptions&mode=Hybrid");

        Assert.Equal("Hybrid", json.GetProperty("retrievalMode").GetString());
        var results = json.GetProperty("results").EnumerateArray().ToList();
        Assert.Equal("Avoid async void", results[0].GetProperty("heading").GetString());
        Assert.True(results[0].GetProperty("score").GetDouble() > 2.0 / 62); // 兩種檢索都排第一：2 / 61
    }

    [PostgresFact]
    public async Task CreateReview_AttachesReferenceFromRuleGuideline()
    {
        await using var factory = new PostgresApiFactory();
        var client = factory.CreateClient();
        await ImportAsync(client, "rev-1", Markdown);

        var response = await client.PostAsJsonAsync("/api/reviews", new
        {
            fileName = "Handler.cs",
            code = "public class Handler\n{\n    public async void Run() { await Task.Delay(1); }\n}\n",
        });

        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        var finding = Assert.Single(json.GetProperty("findings").EnumerateArray(), f => f.GetProperty("diagnosticId").GetString() == "RL0001");
        var reference = Assert.Single(finding.GetProperty("references").EnumerateArray());
        Assert.Equal("https://learn.microsoft.com/dotnet/csharp/asynchronous-programming/async-scenarios", reference.GetProperty("url").GetString());
        Assert.Equal("Asynchronous programming › Avoid async void", reference.GetProperty("title").GetString());
    }

    private static async Task<JsonElement> ImportAsync(HttpClient client, string revision, string content)
    {
        var response = await client.PostAsJsonAsync("/api/knowledge/import", new
        {
            title = "Asynchronous programming",
            sourceUrl = "https://learn.microsoft.com/dotnet/csharp/asynchronous-programming/async-scenarios",
            content,
            sourcePath = SourcePath,
            sourceRevision = revision,
        });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }
}
