using ReviewLens.Application.Knowledge;

namespace ReviewLens.Api.Features.Knowledge.ImportDocument;

public sealed class ImportDocumentResponse
{
    public Guid DocumentId { get; init; }

    /// <summary>Imported：新文件；Updated：內容有變動已重新匯入；Unchanged：內容相同已略過。</summary>
    public ImportOutcome Outcome { get; init; }

    public int ChunkCount { get; init; }

    public string ContentHash { get; init; } = string.Empty;
}
