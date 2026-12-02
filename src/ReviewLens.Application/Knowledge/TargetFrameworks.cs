namespace ReviewLens.Application.Knowledge;

/// <summary>比較目標框架（netX.Y）。</summary>
public static class TargetFrameworks
{
    /// <summary>
    /// 文件是否適用於 Review 的目標框架：文件沒有最低版本、Review 沒有指定目標框架，或任一方格式無法辨識時都視為適用，
    /// 只有確定 Review 的版本比文件的最低版本舊時才排除。
    /// </summary>
    public static bool IsApplicable(string? documentMinimum, string? target) =>
        TryParse(documentMinimum) is not { } minimum || TryParse(target) is not { } version || version >= minimum;

    /// <summary>解析 netX.Y；其他格式（例如 net48、netstandard2.0）回傳 null。</summary>
    public static Version? TryParse(string? targetFramework) =>
        targetFramework is { Length: > 3 } && targetFramework.StartsWith("net", StringComparison.OrdinalIgnoreCase) &&
        targetFramework.Contains('.') && Version.TryParse(targetFramework[3..], out var version)
            ? version
            : null;
}
