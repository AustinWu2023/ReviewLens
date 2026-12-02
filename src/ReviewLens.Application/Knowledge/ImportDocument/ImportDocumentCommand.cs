namespace ReviewLens.Application.Knowledge.ImportDocument;

/// <summary>匯入文件的輸入。Category、RuleId、TargetFramework、Kind 為 null 時使用白名單（sources.json）的設定。</summary>
/// <param name="TargetFramework">最低適用的目標框架（netX.Y）。</param>
/// <param name="Kind">規則類型；AnalyzerRule 必須有規則編號，其他類型不能有。</param>
public sealed record ImportDocumentCommand(
    string Title,
    string SourceUrl,
    string Content,
    string SourcePath,
    string SourceRevision,
    string? Category,
    string? RuleId,
    string? TargetFramework,
    GuidelineKind? Kind = null);

public enum ImportOutcome
{
    /// <summary>新文件，已匯入。</summary>
    Imported,

    /// <summary>同來源的文件內容有變動，已重新匯入。</summary>
    Updated,

    /// <summary>內容雜湊相同，略過。</summary>
    Unchanged,
}

public sealed record ImportDocumentResult(Guid DocumentId, ImportOutcome Outcome, int ChunkCount, string ContentHash);
