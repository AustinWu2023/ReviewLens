using System.Text;
using System.Text.RegularExpressions;

namespace ReviewLens.Infrastructure.Knowledge;

/// <summary>
/// 移除 dotnet/docs 的 DocFX 專用語法，只留下對檢索有意義的文字（計畫書 6.4）。
/// 程式碼區塊內的內容不做任何修改。
/// </summary>
public static partial class DocFxMarkdownCleaner
{
    public static string Clean(string markdown)
    {
        var output = new StringBuilder(markdown.Length);
        var inCodeFence = false;

        foreach (var line in markdown.ReplaceLineEndings("\n").Split('\n'))
        {
            var trimmed = line.TrimStart();
            if (trimmed.StartsWith("```", StringComparison.Ordinal) || trimmed.StartsWith("~~~", StringComparison.Ordinal))
            {
                inCodeFence = !inCodeFence;
                output.Append(line).Append('\n');
                continue;
            }

            if (inCodeFence)
            {
                output.Append(line).Append('\n');
                continue;
            }

            var cleaned = CleanLine(line);
            if (cleaned is not null)
            {
                output.Append(cleaned).Append('\n');
            }
        }

        return output.ToString();
    }

    /// <summary>回傳 null 代表整行移除。</summary>
    private static string? CleanLine(string line)
    {
        // :::code / :::image / :::zone 等擴充語法：引用的檔案不在知識庫內，整行移除。
        if (TripleColonDirective().IsMatch(line))
        {
            return null;
        }

        // 提示區塊：> [!NOTE] → Note:，其餘行首的 > 拿掉。
        var alert = Alert().Match(line);
        if (alert.Success)
        {
            var label = alert.Groups[1].Value;
            return char.ToUpperInvariant(label[0]) + label[1..].ToLowerInvariant() + ":";
        }

        var text = BlockquotePrefix().Replace(line, string.Empty);

        text = Include().Replace(text, string.Empty);
        text = CodeInclude().Replace(text, string.Empty);
        text = Div().Replace(text, string.Empty);
        text = HtmlComment().Replace(text, string.Empty);
        text = Image().Replace(text, string.Empty);
        text = XrefLink().Replace(text, "$1");
        text = Xref().Replace(text, m => m.Groups[1].Value.Replace("%2A", string.Empty).Replace("*", string.Empty));
        text = Link().Replace(text, "$1");

        // 原本有內容、清除後只剩空白的行（例如單獨的 [!INCLUDE]）直接移除。
        return text.Trim().Length == 0 && line.Trim().Length > 0 ? null : text;
    }

    [GeneratedRegex(@"^\s*:::[a-z-]+")]
    private static partial Regex TripleColonDirective();

    [GeneratedRegex(@"^\s*>\s*\[!(NOTE|TIP|IMPORTANT|WARNING|CAUTION)\]\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex Alert();

    [GeneratedRegex(@"^\s*>\s?")]
    private static partial Regex BlockquotePrefix();

    [GeneratedRegex(@"\[!INCLUDE\s*\[[^\]]*\]\([^)]*\)\]", RegexOptions.IgnoreCase)]
    private static partial Regex Include();

    [GeneratedRegex(@"\[!code-[a-z]+\[[^\]]*\]\([^)]*\)\]", RegexOptions.IgnoreCase)]
    private static partial Regex CodeInclude();

    [GeneratedRegex(@"\[!div[^\]]*\]", RegexOptions.IgnoreCase)]
    private static partial Regex Div();

    [GeneratedRegex(@"<!--.*?-->")]
    private static partial Regex HtmlComment();

    [GeneratedRegex(@"!\[[^\]]*\]\([^)]*\)")]
    private static partial Regex Image();

    // 連結文字可以包含一層方括號，例如 [`[Authorize]` attribute](xref:...)。
    [GeneratedRegex(@"\[((?:[^\[\]]|\[[^\[\]]*\])+)\]\(xref:[^)]+\)")]
    private static partial Regex XrefLink();

    [GeneratedRegex(@"<xref:([^>?#]+)[^>]*>")]
    private static partial Regex Xref();

    [GeneratedRegex(@"\[([^\]]+)\]\([^)]+\)")]
    private static partial Regex Link();
}
