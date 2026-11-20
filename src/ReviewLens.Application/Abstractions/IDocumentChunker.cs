namespace ReviewLens.Application.Abstractions;

public interface IDocumentChunker
{
    IReadOnlyList<DocumentChunk> Chunk(string markdown);
}

public sealed record DocumentChunk(string? Heading, string Content);
