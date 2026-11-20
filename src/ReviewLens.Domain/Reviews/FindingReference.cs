using ReviewLens.Domain.Knowledge;

namespace ReviewLens.Domain.Reviews;

/// <summary>Finding 引用的官方文件來源；以識別碼引用知識片段，不直接持有其他 Aggregate。</summary>
public sealed record FindingReference(string Title, string Url, KnowledgeChunkId? ChunkId);
