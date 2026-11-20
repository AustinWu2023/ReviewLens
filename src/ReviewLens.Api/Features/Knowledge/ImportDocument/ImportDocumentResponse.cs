namespace ReviewLens.Api.Features.Knowledge.ImportDocument;

/// <summary>匯入結果。</summary>
/// <param name="DocumentId">文件識別碼。</param>
/// <param name="Outcome">Imported：新文件；Updated：內容有變動已重新匯入；Unchanged：內容相同已略過。</param>
/// <param name="ChunkCount">切塊數量。</param>
/// <param name="ContentHash">內容的 SHA-256。</param>
public sealed record ImportDocumentResponse(Guid DocumentId, ImportOutcome Outcome, int ChunkCount, string ContentHash);

/// <summary>API 對外契約的匯入結果類型；與 Application 的 ImportOutcome 分開定義。</summary>
public enum ImportOutcome
{
    Imported,
    Updated,
    Unchanged,
}
