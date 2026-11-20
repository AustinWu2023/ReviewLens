namespace ReviewLens.Domain.Reviews;

/// <summary>Finding 引用的官方文件來源。</summary>
public sealed record FindingReference(string Title, string Url, Guid? ChunkId);
