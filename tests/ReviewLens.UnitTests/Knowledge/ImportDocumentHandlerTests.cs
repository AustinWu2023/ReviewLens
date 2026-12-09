using ReviewLens.Application.Knowledge;
using ReviewLens.Application.Knowledge.ImportDocument;
using ReviewLens.Domain.Knowledge;
using ReviewLens.Infrastructure.Knowledge;

namespace ReviewLens.UnitTests.Knowledge;

public sealed class ImportDocumentHandlerTests
{
    private const string Url = "https://learn.microsoft.com/dotnet/csharp/async";

    private static readonly FakeCatalog Catalog = new(new KnowledgeSource("docs/async.md", Url, "Async", null));
    private const string Markdown = "# Async\n\n## Avoid async void\n\nUse async Task.\n\n## Naming\n\nUse PascalCase.";

    [Fact]
    public async Task Reimport_SamePathWithNewRevisionAndContent_ReplacesDocument()
    {
        var store = new InMemoryKnowledgeStore();
        var handler = new ImportDocumentHandler(store, new MarkdownHeadingChunker(), Catalog, TimeProvider.System);

        var first = await handler.HandleAsync(Command(revision: "a", content: Markdown), CancellationToken.None);
        var second = await handler.HandleAsync(Command(revision: "b", content: Markdown + "\n\nMore."), CancellationToken.None);

        Assert.Equal(ImportOutcome.Imported, first.Outcome);
        Assert.Equal(ImportOutcome.Updated, second.Outcome);
        var stored = await store.FindBySourceKeyAsync("docs/async.md", CancellationToken.None);
        Assert.Equal(second.DocumentId, stored!.Id.Value);
        Assert.Equal("b", stored.SourceRevision);
    }

    [Fact]
    public async Task Reimport_SameContentWithNewRevision_IsUnchanged()
    {
        var store = new InMemoryKnowledgeStore();
        var handler = new ImportDocumentHandler(store, new MarkdownHeadingChunker(), Catalog, TimeProvider.System);

        var first = await handler.HandleAsync(Command(revision: "a", content: Markdown), CancellationToken.None);
        var second = await handler.HandleAsync(Command(revision: "b", content: Markdown), CancellationToken.None);

        Assert.Equal(ImportOutcome.Unchanged, second.Outcome);
        Assert.Equal(first.DocumentId, second.DocumentId);
    }

    [Fact]
    public async Task Reimport_SameContentWithDifferentChunking_IsUpdated()
    {
        var store = new InMemoryKnowledgeStore();
        await new ImportDocumentHandler(store, new FixedChunker("old"), Catalog, TimeProvider.System)
            .HandleAsync(Command(revision: "a", content: Markdown), CancellationToken.None);

        var second = await new ImportDocumentHandler(store, new FixedChunker("new"), Catalog, TimeProvider.System)
            .HandleAsync(Command(revision: "a", content: Markdown), CancellationToken.None);

        Assert.Equal(ImportOutcome.Updated, second.Outcome);
        var stored = await store.FindBySourceKeyAsync("docs/async.md", CancellationToken.None);
        Assert.Equal("new", Assert.Single(stored!.Chunks).Content);
    }

    [Fact]
    public async Task Import_WithEmbedder_PassesOneVectorPerChunk_WithTitleAndHeading()
    {
        var repository = new RecordingRepository();
        var embedder = new RecordingEmbedder();
        var handler = new ImportDocumentHandler(repository, new MarkdownHeadingChunker(), Catalog, TimeProvider.System, embedder);

        var result = await handler.HandleAsync(Command(revision: "a", content: Markdown), CancellationToken.None);

        Assert.Equal(2, result.ChunkCount);
        Assert.Equal("recording-model", repository.Embeddings!.Model);
        Assert.Equal(2, repository.Embeddings.Vectors.Count);
        Assert.StartsWith("Async - Avoid async void\n\n", embedder.Texts[0]);
    }

    [Fact]
    public async Task Import_WithoutEmbedder_SavesWithoutVectors()
    {
        var repository = new RecordingRepository();
        var handler = new ImportDocumentHandler(repository, new MarkdownHeadingChunker(), Catalog, TimeProvider.System);

        await handler.HandleAsync(Command(revision: "a", content: Markdown), CancellationToken.None);

        Assert.True(repository.Saved);
        Assert.Null(repository.Embeddings);
    }

    [Fact]
    public async Task Import_PathNotInWhitelist_IsRejected()
    {
        var handler = new ImportDocumentHandler(new RecordingRepository(), new MarkdownHeadingChunker(), Catalog, TimeProvider.System);

        var ex = await Assert.ThrowsAsync<KnowledgeSourceNotAllowedException>(() =>
            handler.HandleAsync(Command("a", Markdown) with { SourcePath = "docs/other.md" }, CancellationToken.None));
        Assert.Equal(nameof(ImportDocumentCommand.SourcePath), ex.Field);
    }

    [Fact]
    public async Task Import_UrlDifferentFromWhitelist_IsRejected()
    {
        var repository = new RecordingRepository();
        var handler = new ImportDocumentHandler(repository, new MarkdownHeadingChunker(), Catalog, TimeProvider.System);

        var ex = await Assert.ThrowsAsync<KnowledgeSourceNotAllowedException>(() =>
            handler.HandleAsync(Command("a", Markdown) with { SourceUrl = "https://example.com/async" }, CancellationToken.None));
        Assert.Equal(nameof(ImportDocumentCommand.SourceUrl), ex.Field);
        Assert.False(repository.Saved);
    }

    [Fact]
    public async Task Import_WithoutMetadata_UsesTheWhitelist()
    {
        var store = new InMemoryKnowledgeStore();
        var catalog = new FakeCatalog(new KnowledgeSource(
            "docs/async.md", Url, "Async", "CA2007", Kind: ReviewLens.Application.Knowledge.GuidelineKind.AnalyzerRule, TargetFramework: "net9.0"));

        await new ImportDocumentHandler(store, new MarkdownHeadingChunker(), catalog, TimeProvider.System)
            .HandleAsync(Command("a", Markdown), CancellationToken.None);

        var stored = await store.FindBySourceKeyAsync("docs/async.md", CancellationToken.None);
        Assert.Equal(("Async", "CA2007", "net9.0", ReviewLens.Domain.Knowledge.GuidelineKind.AnalyzerRule), (stored!.Category, stored.RuleId?.Value, stored.TargetFramework, stored.Kind));
    }

    [Fact]
    public async Task Reimport_SameContentWithChangedWhitelistMetadata_IsUpdated()
    {
        var store = new InMemoryKnowledgeStore();
        await new ImportDocumentHandler(store, new MarkdownHeadingChunker(), Catalog, TimeProvider.System)
            .HandleAsync(Command("a", Markdown), CancellationToken.None);
        var restyled = new FakeCatalog(new KnowledgeSource("docs/async.md", Url, "Async", null, Kind: ReviewLens.Application.Knowledge.GuidelineKind.CodingStyle));

        var second = await new ImportDocumentHandler(store, new MarkdownHeadingChunker(), restyled, TimeProvider.System)
            .HandleAsync(Command("a", Markdown), CancellationToken.None);

        Assert.Equal(ImportOutcome.Updated, second.Outcome);
        Assert.Equal(ReviewLens.Domain.Knowledge.GuidelineKind.CodingStyle, (await store.FindBySourceKeyAsync("docs/async.md", CancellationToken.None))!.Kind);
    }

    [Fact]
    public async Task Import_WithKindInconsistentWithRuleId_IsRejected()
    {
        var repository = new RecordingRepository();
        var handler = new ImportDocumentHandler(repository, new MarkdownHeadingChunker(), Catalog, TimeProvider.System);

        var ex = await Assert.ThrowsAsync<KnowledgeSourceNotAllowedException>(() =>
            handler.HandleAsync(Command("a", Markdown) with { Kind = ReviewLens.Application.Knowledge.GuidelineKind.AnalyzerRule }, CancellationToken.None));

        Assert.Equal(nameof(ImportDocumentCommand.Kind), ex.Field);
        Assert.False(repository.Saved);
    }

    private static ImportDocumentCommand Command(string revision, string content) =>
        new("Async", Url, content, "docs/async.md", revision, null, null, null);

    private sealed class FixedChunker(string content) : IDocumentChunker
    {
        public IReadOnlyList<DocumentChunk> Chunk(string markdown) => [new DocumentChunk("Heading", content)];
    }

    private sealed class FakeCatalog(params KnowledgeSource[] sources) : IKnowledgeSourceCatalog
    {
        public IReadOnlyList<KnowledgeRepository> Repositories => [];

        public IReadOnlyCollection<KnowledgeSource> Sources => sources;

        public KnowledgeSource? Find(string sourcePath) => sources.FirstOrDefault(s => s.Path == sourcePath);
    }

    private sealed class RecordingRepository : IKnowledgeRepository
    {
        public bool Saved { get; private set; }

        public ChunkEmbeddings? Embeddings { get; private set; }

        public Task<KnowledgeDocument?> FindBySourceKeyAsync(string sourceKey, CancellationToken cancellationToken) =>
            Task.FromResult<KnowledgeDocument?>(null);

        public Task SaveAsync(KnowledgeDocument document, KnowledgeDocument? replaces, ChunkEmbeddings? embeddings, CancellationToken cancellationToken)
        {
            Saved = true;
            Embeddings = embeddings;
            return Task.CompletedTask;
        }
    }

    private sealed class RecordingEmbedder : ITextEmbedder
    {
        public List<string> Texts { get; } = [];

        public int Dimensions => 3;

        public string ModelName => "recording-model";

        public Task<IReadOnlyList<ReadOnlyMemory<float>>> EmbedAsync(IReadOnlyList<string> texts, CancellationToken cancellationToken)
        {
            Texts.AddRange(texts);
            return Task.FromResult<IReadOnlyList<ReadOnlyMemory<float>>>(texts.Select(_ => new ReadOnlyMemory<float>([1f, 0f, 0f])).ToList());
        }
    }
}
