namespace ReviewLens.Application.Knowledge;

/// <summary>知識庫的章節目錄（文件標題 › 章節標題），讓 LLM 依程式碼挑選可能違反的章節。</summary>
public interface IGuidelineSectionCatalog
{
    /// <summary>
    /// 依文件路徑與片段順序列出符合文件層級篩選條件的章節（同一章節只列一次）。
    /// 沒有標題的片段（文件開頭的介紹）不列入：介紹不是具體的規範。
    /// </summary>
    Task<IReadOnlyList<GuidelineSection>> ListSectionsAsync(KnowledgeSearchFilter? filter, CancellationToken cancellationToken);
}

/// <summary>知識庫中的一個章節。</summary>
/// <param name="SourcePath">文件的 Repository 路徑，用來在章節內檢索。</param>
/// <param name="Title">文件標題。</param>
/// <param name="Heading">章節標題（片段的 Heading）。</param>
public sealed record GuidelineSection(string SourcePath, string Title, string Heading);
