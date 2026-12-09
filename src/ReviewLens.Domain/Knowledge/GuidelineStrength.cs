namespace ReviewLens.Domain.Knowledge;

/// <summary>
/// Framework Design Guidelines 條目的強度，取自片段開頭的標記：✔️ DO、✔️ CONSIDER、❌ AVOID、❌ DO NOT。
/// 沒有標記的片段（多數文件）沒有強度。
/// </summary>
public enum GuidelineStrength
{
    /// <summary>✔️ DO：應該一律遵守。</summary>
    Do,

    /// <summary>✔️ CONSIDER：一般情況下應該遵守。</summary>
    Consider,

    /// <summary>❌ AVOID：一般情況下不應該這樣做。</summary>
    Avoid,

    /// <summary>❌ DO NOT：一律不應該這樣做。</summary>
    DoNot,
}

/// <summary>從片段內容辨識 <see cref="GuidelineStrength"/>。</summary>
public static class GuidelineStrengths
{
    private static readonly (string Marker, GuidelineStrength Strength)[] Markers =
    [
        ("✔️ DO", GuidelineStrength.Do),
        ("✔️ CONSIDER", GuidelineStrength.Consider),
        ("❌ AVOID", GuidelineStrength.Avoid),
        ("❌ DO NOT", GuidelineStrength.DoNot),
    ];

    /// <summary>回傳最先出現的標記；同一個片段有多個條目時（例如表格同一列列出兩條），以第一條為準。</summary>
    public static GuidelineStrength? Detect(string content)
    {
        GuidelineStrength? strength = null;
        var first = int.MaxValue;
        foreach (var (marker, value) in Markers)
        {
            var index = IndexOfMarker(content, marker);
            if (index >= 0 && index < first)
            {
                first = index;
                strength = value;
            }
        }

        return strength;
    }

    /// <summary>標記後必須是空白或結尾，避免 ✔️ DOCUMENT 之類的字被當成 ✔️ DO。</summary>
    private static int IndexOfMarker(string content, string marker)
    {
        for (var index = content.IndexOf(marker, StringComparison.Ordinal); index >= 0;
             index = content.IndexOf(marker, index + 1, StringComparison.Ordinal))
        {
            var end = index + marker.Length;
            if (end == content.Length || char.IsWhiteSpace(content[end]))
            {
                return index;
            }
        }

        return -1;
    }
}
