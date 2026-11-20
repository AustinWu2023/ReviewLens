using System.Text;
using ReviewLens.Application.Knowledge;

namespace ReviewLens.Infrastructure.Knowledge;

/// <summary>
/// 依 H2 / H3 標題切塊；過長的章節再依長度切分並保留重疊（計畫書 6.2）。
/// 會略過 YAML front matter 與 H1 文件標題、清除 DocFX 語法（<see cref="DocFxMarkdownCleaner"/>），
/// 且不把程式碼區塊內的 # 當成標題。
/// </summary>
public sealed class MarkdownHeadingChunker : IDocumentChunker
{
    public const int MaxChunkLength = 2000;
    public const int Overlap = 200;

    /// <summary>只有連結清單、沒有規範內容的章節；清除連結後只剩標題，會干擾檢索與引用，因此不切成片段。</summary>
    public static readonly IReadOnlySet<string> SkippedSections = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "See also",
        "Related links",
        "Related content",
        "Next steps",
    };

    public IReadOnlyList<DocumentChunk> Chunk(string markdown)
    {
        var lines = DocFxMarkdownCleaner.Clean(StripFrontMatter(markdown.ReplaceLineEndings("\n"))).Split('\n');
        var sections = new List<DocumentChunk>();
        var buffer = new StringBuilder();
        string? heading = null;
        var inCodeFence = false;

        foreach (var line in lines)
        {
            var trimmed = line.TrimStart();
            if (trimmed.StartsWith("```", StringComparison.Ordinal) || trimmed.StartsWith("~~~", StringComparison.Ordinal))
            {
                inCodeFence = !inCodeFence;
            }

            if (!inCodeFence && TryParseSectionHeading(trimmed, out var newHeading))
            {
                Flush(sections, heading, buffer);
                heading = newHeading;
                continue;
            }

            if (heading is not null && SkippedSections.Contains(heading))
            {
                continue;
            }

            // H1 是文件標題，已存在 KnowledgeDocument.Title，不放進片段內容。
            if (!inCodeFence && trimmed.StartsWith("# ", StringComparison.Ordinal))
            {
                continue;
            }

            buffer.AppendLine(line);
        }

        Flush(sections, heading, buffer);
        return sections.SelectMany(SplitLongSection).ToList();
    }

    private static bool TryParseSectionHeading(string line, out string heading)
    {
        heading = string.Empty;
        foreach (var prefix in (string[])["### ", "## "])
        {
            if (line.StartsWith(prefix, StringComparison.Ordinal))
            {
                heading = line[prefix.Length..].Trim().TrimEnd('#').Trim();
                return heading.Length > 0;
            }
        }

        return false;
    }

    private static void Flush(List<DocumentChunk> sections, string? heading, StringBuilder buffer)
    {
        var content = buffer.ToString().Trim();
        buffer.Clear();
        if (content.Length > 0)
        {
            sections.Add(new DocumentChunk(heading, content));
        }
    }

    private static IEnumerable<DocumentChunk> SplitLongSection(DocumentChunk section)
    {
        if (section.Content.Length <= MaxChunkLength)
        {
            yield return section;
            yield break;
        }

        const int step = MaxChunkLength - Overlap;
        for (var start = 0; start < section.Content.Length; start += step)
        {
            var length = Math.Min(MaxChunkLength, section.Content.Length - start);
            yield return section with { Content = section.Content.Substring(start, length).Trim() };
            if (start + length >= section.Content.Length)
            {
                yield break;
            }
        }
    }

    private static string StripFrontMatter(string markdown)
    {
        if (!markdown.StartsWith("---\n", StringComparison.Ordinal))
        {
            return markdown;
        }

        var end = markdown.IndexOf("\n---\n", 4, StringComparison.Ordinal);
        return end < 0 ? markdown : markdown[(end + 5)..];
    }
}
