using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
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

    [PostgresFact]
    public async Task Search_WithMetadataFilters_AppliesThemInEveryMode()
    {
        await using var factory = new PostgresApiFactory();
        var client = factory.CreateClient();
        await ImportAsync(client, "rev-1", Markdown);
        await ImportAsync(
            client, "docs/standard/design-guidelines/names-of-classes-structs-and-interfaces.md",
            "https://learn.microsoft.com/dotnet/standard/design-guidelines/names-of-classes-structs-and-interfaces",
            "# Names of Classes\n\n## Classes\n\n✔️ DO name classes with nouns.\n\n❌ DO NOT give class names a prefix.");
        await ImportAsync(
            client, "docs/fundamentals/code-analysis/quality-rules/ca2007.md",
            "https://learn.microsoft.com/dotnet/fundamentals/code-analysis/quality-rules/ca2007",
            "# CA2007\n\n## Cause\n\nAn asynchronous method awaits a Task directly; call ConfigureAwait on the task.");
        await ImportAsync(
            client, "aspnetcore/performance/caching/hybrid.md",
            "https://learn.microsoft.com/aspnet/core/performance/caching/hybrid",
            "# HybridCache\n\n## Overview\n\nHybridCache stores async results in a two-level cache.");

        foreach (var mode in new[] { "Keyword", "Vector", "Hybrid" })
        {
            async Task<List<JsonElement>> Search(string filter) =>
                (await client.GetFromJsonAsync<JsonElement>($"/api/knowledge/search?query=async%20class%20names%20task%20cache&mode={mode}&topK=20&{filter}"))
                .GetProperty("results").EnumerateArray().ToList();

            var strong = await Search("strength=DoNot");
            Assert.Equal(["DoNot"], strong.Select(r => r.GetProperty("strength").GetString()).Distinct());

            var rule = await Search("ruleId=ca2007");
            Assert.NotEmpty(rule);
            Assert.All(rule, r => Assert.Equal(("CA2007", "AnalyzerRule", "Async"), (r.GetProperty("ruleId").GetString(), r.GetProperty("kind").GetString(), r.GetProperty("category").GetString())));

            var guidance = await Search("kind=DesignGuideline&targetFramework=net8.0");
            Assert.NotEmpty(guidance);
            Assert.DoesNotContain(guidance, r => r.GetProperty("sourceUrl").GetString()!.Contains("hybrid", StringComparison.Ordinal));
            Assert.Contains(await Search("kind=DesignGuideline&targetFramework=net9.0"), r => r.GetProperty("targetFramework").GetString() == "net9.0");

            Assert.Empty(await Search("category=Security"));
        }
    }

    [PostgresFact]
    public async Task SectionCatalog_ListsHeadedSections_OfMatchingDocuments_InDocumentOrder()
    {
        await using var factory = new PostgresApiFactory();
        await AssertSectionCatalogAsync(factory);
    }

    [Fact]
    public async Task SectionCatalog_InMemory_ListsTheSameSections()
    {
        await using var factory = new ApiFactory();
        await AssertSectionCatalogAsync(factory);
    }

    /// <summary>只列有標題的章節、同一章節只列一次；排除 Analyzer 規則頁與最低版本比目標框架新的文件。</summary>
    private static async Task AssertSectionCatalogAsync(ApiFactory factory)
    {
        var client = factory.CreateClient();
        await ImportAsync(
            client, "docs/standard/design-guidelines/names-of-classes-structs-and-interfaces.md",
            "https://learn.microsoft.com/dotnet/standard/design-guidelines/names-of-classes-structs-and-interfaces",
            "# Names of Classes\n\nIntroduction without a section.\n\n## Classes\n\n✔️ DO name classes with nouns.\n\n❌ DO NOT give class names a prefix.\n\n## Interfaces\n\n✔️ DO prefix interface names with the letter I.");
        await ImportAsync(client, "rev-1", Markdown);
        await ImportAsync(
            client, "docs/fundamentals/code-analysis/quality-rules/ca2007.md",
            "https://learn.microsoft.com/dotnet/fundamentals/code-analysis/quality-rules/ca2007",
            "# CA2007\n\n## Cause\n\nAn asynchronous method awaits a Task directly.");
        await ImportAsync(
            client, "aspnetcore/performance/caching/hybrid.md",
            "https://learn.microsoft.com/aspnet/core/performance/caching/hybrid",
            "# HybridCache\n\n## Overview\n\nHybridCache stores async results in a two-level cache.");

        await using var scope = factory.Services.CreateAsyncScope();
        var catalog = scope.ServiceProvider.GetRequiredService<ReviewLens.Application.Knowledge.IGuidelineSectionCatalog>();
        var sections = await catalog.ListSectionsAsync(
            new ReviewLens.Application.Knowledge.KnowledgeSearchFilter(
                Kinds: ReviewLens.Application.Reviews.CreateReview.GuidelineReferenceFinder.RelatedKinds, TargetFramework: "net8.0"),
            CancellationToken.None);

        Assert.Equal(
            [
                (SourcePath, "Avoid async void"),
                (SourcePath, "Naming conventions"),
                ("docs/standard/design-guidelines/names-of-classes-structs-and-interfaces.md", "Classes"),
                ("docs/standard/design-guidelines/names-of-classes-structs-and-interfaces.md", "Interfaces"),
            ],
            sections.Select(s => (s.SourcePath, s.Heading)));
        Assert.Equal("Asynchronous programming", sections[0].Title);
    }

    [PostgresFact]
    public async Task Reimport_AfterMetadataColumnsWereEmpty_FillsStrength()
    {
        await using var factory = new PostgresApiFactory();
        var client = factory.CreateClient();
        const string path = "docs/standard/design-guidelines/names-of-classes-structs-and-interfaces.md";
        const string url = "https://learn.microsoft.com/dotnet/standard/design-guidelines/names-of-classes-structs-and-interfaces";
        const string content = "# Names of Classes\n\n## Classes\n\n✔️ DO name classes with nouns.";
        await ImportAsync(client, path, url, content);

        // 模擬遷移前匯入的資料：規範強度是空的。內容相同也要重新匯入，把強度補上。
        await using (var db = PostgresDatabaseFixture.CreateDbContext())
        {
            await db.Database.ExecuteSqlRawAsync("UPDATE knowledge_chunks SET strength = NULL");
        }

        var again = await ImportAsync(client, path, url, content);

        Assert.Equal("Updated", again.GetProperty("outcome").GetString());
        await using var check = PostgresDatabaseFixture.CreateDbContext();
        Assert.Equal(
            [ReviewLens.Domain.Knowledge.GuidelineStrength.Do],
            await check.KnowledgeChunks.Select(c => c.Strength).Where(s => s != null).Select(s => s!.Value).ToListAsync());
    }

    private static async Task<JsonElement> ImportAsync(HttpClient client, string sourcePath, string sourceUrl, string content)
    {
        var response = await client.PostAsJsonAsync("/api/knowledge/import", new
        {
            title = sourcePath,
            sourceUrl,
            content,
            sourcePath,
            sourceRevision = "rev-1",
        });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonElement>();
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
