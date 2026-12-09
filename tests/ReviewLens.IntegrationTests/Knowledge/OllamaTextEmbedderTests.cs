using System.Numerics.Tensors;
using Microsoft.Extensions.DependencyInjection;
using ReviewLens.Application.Knowledge;
using ReviewLens.IntegrationTests.TestSupport;

namespace ReviewLens.IntegrationTests.Knowledge;

/// <summary>呼叫本機 Ollama 的 bge-m3；沒有 Ollama 時略過。</summary>
public sealed class OllamaTextEmbedderTests
{
    [Fact]
    public async Task TextEmbedder_IsNotRegistered_WithoutOllamaBaseUrl()
    {
        await using var factory = new ApiFactory();

        Assert.Null(factory.Services.GetService<ITextEmbedder>());
    }

    [OllamaFact]
    public async Task EmbedAsync_WithBgeM3_Returns1024Dimensions()
    {
        await using var factory = new LocalOllamaApiFactory();
        var embedder = factory.Services.GetRequiredService<ITextEmbedder>();

        var vectors = await embedder.EmbedAsync(["使用 async/await 撰寫非同步程式碼", "Dispose pattern"], CancellationToken.None);

        Assert.Equal(1024, embedder.Dimensions);
        Assert.Equal(2, vectors.Count);
        Assert.All(vectors, v => Assert.Equal(1024, v.Length));
    }

    [OllamaFact]
    public async Task EmbedAsync_RelatedTextsAreCloser_AcrossLanguages()
    {
        await using var factory = new LocalOllamaApiFactory();
        var embedder = factory.Services.GetRequiredService<ITextEmbedder>();

        var vectors = await embedder.EmbedAsync(
            [
                "如何在 C# 中正確使用 async 與 await",
                "Asynchronous programming with async and await in C#",
                "PostgreSQL 資料庫備份與還原",
            ],
            CancellationToken.None);

        var related = TensorPrimitives.CosineSimilarity(vectors[0].Span, vectors[1].Span);
        var unrelated = TensorPrimitives.CosineSimilarity(vectors[0].Span, vectors[2].Span);
        Assert.True(related > unrelated, $"相關 {related:F3} 應大於不相關 {unrelated:F3}");
    }
}
