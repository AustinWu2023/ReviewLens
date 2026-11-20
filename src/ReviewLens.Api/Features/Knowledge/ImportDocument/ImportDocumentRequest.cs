namespace ReviewLens.Api.Features.Knowledge.ImportDocument;

public sealed class ImportDocumentRequest
{
    /// <summary>文件標題。</summary>
    public string Title { get; init; } = string.Empty;

    /// <summary>官方文件 URL。</summary>
    public string SourceUrl { get; init; } = string.Empty;

    /// <summary>Markdown 原始內容。</summary>
    public string Content { get; init; } = string.Empty;

    /// <summary>原始 Markdown 在 Repository 中的路徑。</summary>
    public string? SourcePath { get; init; }

    /// <summary>Git commit 或版本識別。</summary>
    public string? SourceRevision { get; init; }

    /// <summary>分類，例如 Naming、Style、Reliability。</summary>
    public string? Category { get; init; }

    /// <summary>CAxxxx / IDExxxx 規則代碼。</summary>
    public string? RuleId { get; init; }

    public string? TargetFramework { get; init; }
}
