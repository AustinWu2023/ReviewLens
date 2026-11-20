using Microsoft.Extensions.AI;
using ReviewLens.Infrastructure.Knowledge;
using ReviewLens.Infrastructure.Ollama;

namespace ReviewLens.UnitTests.Knowledge;

public sealed class OllamaTextEmbedderTests
{
    private static readonly OllamaOptions Options = new() { EmbeddingModel = "bge-m3", EmbeddingDimensions = 3 };

    [Fact]
    public async Task EmbedAsync_ReturnsVectorsInInputOrder_AndPassesModelId()
    {
        var generator = new FakeEmbeddingGenerator(dimensions: 3);
        var embedder = new OllamaTextEmbedder(generator, Options);

        var vectors = await embedder.EmbedAsync(["a", "bb"], CancellationToken.None);

        Assert.Equal([1f, 1f, 1f], vectors[0].ToArray());
        Assert.Equal([2f, 2f, 2f], vectors[1].ToArray());
        Assert.Equal("bge-m3", generator.LastModelId);
    }

    [Fact]
    public async Task EmbedAsync_WithEmptyInput_DoesNotCallGenerator()
    {
        var generator = new FakeEmbeddingGenerator(dimensions: 3);
        var embedder = new OllamaTextEmbedder(generator, Options);

        var vectors = await embedder.EmbedAsync([], CancellationToken.None);

        Assert.Empty(vectors);
        Assert.Equal(0, generator.CallCount);
    }

    [Fact]
    public async Task EmbedAsync_WithDimensionMismatch_Throws()
    {
        var embedder = new OllamaTextEmbedder(new FakeEmbeddingGenerator(dimensions: 768), Options);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(
            () => embedder.EmbedAsync(["a"], CancellationToken.None));
        Assert.Contains("768", ex.Message);
    }

    /// <summary>每段文字回傳「長度」填滿的向量，方便驗證順序。</summary>
    private sealed class FakeEmbeddingGenerator(int dimensions) : IEmbeddingGenerator<string, Embedding<float>>
    {
        public int CallCount { get; private set; }

        public string? LastModelId { get; private set; }

        public Task<GeneratedEmbeddings<Embedding<float>>> GenerateAsync(
            IEnumerable<string> values,
            EmbeddingGenerationOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            CallCount++;
            LastModelId = options?.ModelId;
            var embeddings = values.Select(v => new Embedding<float>(Enumerable.Repeat((float)v.Length, dimensions).ToArray()));
            return Task.FromResult(new GeneratedEmbeddings<Embedding<float>>(embeddings));
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public void Dispose()
        {
        }
    }
}
