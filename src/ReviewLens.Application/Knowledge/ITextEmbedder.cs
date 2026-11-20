namespace ReviewLens.Application.Knowledge;

/// <summary>把文字轉成向量，供語意檢索使用。</summary>
public interface ITextEmbedder
{
    /// <summary>向量維度，需與資料庫的向量欄位一致。</summary>
    int Dimensions { get; }

    /// <summary>產生向量的模型名稱，會與向量一起保存。</summary>
    string ModelName { get; }

    /// <summary>依輸入順序回傳每段文字的向量。</summary>
    Task<IReadOnlyList<ReadOnlyMemory<float>>> EmbedAsync(IReadOnlyList<string> texts, CancellationToken cancellationToken);
}
