using Microsoft.Extensions.AI;
using ReviewLens.Application.Knowledge;
using ReviewLens.Infrastructure.Ollama;

namespace ReviewLens.Infrastructure.Knowledge;

/// <summary>透過 Ollama（預設 bge-m3）產生文字向量。</summary>
public sealed class OllamaTextEmbedder(IEmbeddingGenerator<string, Embedding<float>> generator, OllamaOptions options)
    : ITextEmbedder
{
    public int Dimensions => options.EmbeddingDimensions;

    public string ModelName => options.EmbeddingModel;

    public async Task<IReadOnlyList<ReadOnlyMemory<float>>> EmbedAsync(IReadOnlyList<string> texts, CancellationToken cancellationToken)
    {
        if (texts.Count == 0)
        {
            return [];
        }

        var embeddings = await generator.GenerateAsync(
            texts,
            new EmbeddingGenerationOptions { ModelId = options.EmbeddingModel },
            cancellationToken);

        if (embeddings.Count != texts.Count)
        {
            throw new InvalidOperationException($"向量數量 {embeddings.Count} 與輸入數量 {texts.Count} 不一致。");
        }

        // 維度不符代表模型設定錯誤，存進資料庫前就要擋下來。
        var mismatch = embeddings.FirstOrDefault(e => e.Vector.Length != Dimensions);
        if (mismatch is not null)
        {
            throw new InvalidOperationException(
                $"模型 {options.EmbeddingModel} 輸出 {mismatch.Vector.Length} 維，與設定的 {Dimensions} 維不一致。");
        }

        return embeddings.Select(e => e.Vector).ToList();
    }
}
