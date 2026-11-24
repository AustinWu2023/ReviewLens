using System.Text;
using System.Text.RegularExpressions;
using ReviewLens.Application.Knowledge;

namespace ReviewLens.Infrastructure.Knowledge;

/// <summary>
/// 依 H2 / H3 標題切塊；章節內有兩條以上規範條目時，再以條目為單位切塊（計畫書 16.4）：
/// 設計指南以 ✔️／❌ 開頭的規範（含表格列）、程式碼慣例的頂層項目（<c>- </c>）各自成為一個片段，
/// 片段的標題仍是章節名稱。一個片段只有一條規範，檢索與規範檢查都能對準單一規範。
/// 過長的片段再依長度切分並保留重疊（計畫書 6.2）。
/// 會略過 YAML front matter 與 H1 文件標題、清除 DocFX 語法（<see cref="DocFxMarkdownCleaner"/>），
/// 且不把程式碼區塊內的 # 當成標題。
/// </summary>
public sealed partial class MarkdownHeadingChunker : IDocumentChunker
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
        return sections.SelectMany(SplitItems).SelectMany(SplitLongSection).ToList();
    }

    /// <summary>章節內有兩條以上規範條目時，每條各成一個片段；條目前的說明文字（不只表格標題時）另成一個片段。</summary>
    internal static IEnumerable<DocumentChunk> SplitItems(DocumentChunk section)
    {
        var lines = section.Content.Split('\n');
        var starts = new List<int>();
        var inCodeFence = false;
        for (var i = 0; i < lines.Length; i++)
        {
            var trimmed = lines[i].TrimStart();
            if (trimmed.StartsWith("```", StringComparison.Ordinal) || trimmed.StartsWith("~~~", StringComparison.Ordinal))
            {
                inCodeFence = !inCodeFence;
            }
            else if (!inCodeFence && IsItemStart(lines[i]))
            {
                starts.Add(i);
            }
        }

        if (starts.Count < 2)
        {
            yield return section;
            yield break;
        }

        var segments = new List<string>();
        var intro = string.Join('\n', lines[..starts[0]]).Trim();
        if (intro.Split('\n').Any(l => l.Trim().Length > 0 && !l.TrimStart().StartsWith('|')))
        {
            segments.Add(intro);
        }

        for (var i = 0; i < starts.Count; i++)
        {
            var end = i + 1 < starts.Count ? starts[i + 1] : lines.Length;
            var item = string.Join('\n', lines[starts[i]..end]).Trim();

            // 只列出名稱的項目（例如 `CoolStuff.Azure`）不是規範，併回前一個片段。
            if (segments.Count > 0 && ProseWords(item) < 2)
            {
                segments[^1] += "\n" + item;
            }
            else if (item.Length > 0)
            {
                segments.Add(item);
            }
        }

        foreach (var segment in segments)
        {
            yield return section with { Content = segment };
        }
    }

    /// <summary>去掉反引號內的程式碼後的單字數。</summary>
    private static int ProseWords(string item) =>
        InlineCode().Replace(item, " ").Split([' ', '\n', '-', '*', '|'], StringSplitOptions.RemoveEmptyEntries)
            .Count(w => w.Any(char.IsLetter));

    [GeneratedRegex("`[^`]*`")]
    private static partial Regex InlineCode();

    /// <summary>規範條目的開頭：✔️／❌ 開頭的行、含 ✔️／❌ 的表格列，或沒有縮排的清單項目。</summary>
    private static bool IsItemStart(string line) =>
        line.TrimStart().StartsWith("✔️", StringComparison.Ordinal) || line.TrimStart().StartsWith("❌", StringComparison.Ordinal) ||
        (line.StartsWith('|') && (line.Contains("✔️", StringComparison.Ordinal) || line.Contains("❌", StringComparison.Ordinal))) ||
        line.StartsWith("- ", StringComparison.Ordinal) || line.StartsWith("* ", StringComparison.Ordinal);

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
