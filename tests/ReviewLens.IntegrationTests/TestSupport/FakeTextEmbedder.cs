using ReviewLens.Application.Knowledge;

namespace ReviewLens.IntegrationTests.TestSupport;

/// <summary>
/// 不需要 Ollama 的確定性向量：把每個英文單字雜湊到 1024 維中的一格再正規化。
/// 共用單字越多，cosine 相似度越高，足以驗證 pgvector 的儲存與排序。
/// </summary>
public sealed class FakeTextEmbedder : ITextEmbedder
{
    public const string Model = "fake-hash";

    public int Dimensions => 1024;

    public string ModelName => Model;

    public Task<IReadOnlyList<ReadOnlyMemory<float>>> EmbedAsync(IReadOnlyList<string> texts, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<ReadOnlyMemory<float>>>(texts.Select(Embed).ToList());

    private ReadOnlyMemory<float> Embed(string text)
    {
        var vector = new float[Dimensions];
        var words = text.ToLowerInvariant()
            .Split(text.Where(c => !char.IsLetterOrDigit(c)).Distinct().ToArray(), StringSplitOptions.RemoveEmptyEntries);

        foreach (var word in words)
        {
            vector[(int)(StableHash(word) % (uint)Dimensions)] += 1;
        }

        vector[0] += 0.01f; // 避免全零向量（cosine 距離無法計算）
        var norm = MathF.Sqrt(vector.Sum(v => v * v));
        return vector.Select(v => v / norm).ToArray();
    }

    /// <summary>FNV-1a；string.GetHashCode 每次執行都不同，不適合用在這裡。</summary>
    private static uint StableHash(string value)
    {
        var hash = 2166136261;
        foreach (var c in value)
        {
            hash = (hash ^ c) * 16777619;
        }

        return hash;
    }
}
