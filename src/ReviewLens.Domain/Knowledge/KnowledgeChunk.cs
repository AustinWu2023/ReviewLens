namespace ReviewLens.Domain.Knowledge;

/// <summary>官方文件的切塊片段。Embedding 會在接上 pgvector 後加入。</summary>
public sealed record KnowledgeChunk(Guid Id, Guid DocumentId, int ChunkIndex, string? Heading, string Content);
