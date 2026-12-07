using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace ReviewLens.Application.Reviews;

/// <summary>
/// 呼叫端提供的專案設定（選用）：.csproj 與 .editorconfig 的內容。只當文字解析，不執行 MSBuild、不載入任何檔案或套件。
/// </summary>
/// <param name="ProjectFile">已解析的 .csproj 設定；沒有提供時為 null。</param>
/// <param name="EditorConfig">.editorconfig 的內容；沒有提供時為 null。</param>
public sealed record ProjectSettings(ProjectFileSettings? ProjectFile, string? EditorConfig)
{
    /// <summary>兩者都沒有提供時回傳 null。.csproj 必須已通過 <see cref="ProjectFileSettings.TryParse"/> 的檢查。</summary>
    public static ProjectSettings? From(string? projectFile, string? editorConfig)
    {
        var project = string.IsNullOrWhiteSpace(projectFile) ? null : ProjectFileSettings.Parse(projectFile);
        var config = string.IsNullOrWhiteSpace(editorConfig) ? null : ProjectFileSettings.WithoutByteOrderMark(editorConfig);
        return project is null && config is null ? null : new ProjectSettings(project, config);
    }

    /// <summary>摘要中說明套用了哪些設定，例如「已套用專案設定（.csproj：Nullable enable、ImplicitUsings；.editorconfig）。」</summary>
    public string Describe()
    {
        List<string> parts = [];
        if (ProjectFile is { } project)
        {
            var items = project.DescribeItems();
            parts.Add(items.Count == 0 ? ".csproj" : $".csproj：{string.Join("、", items)}");
        }

        if (EditorConfig is not null)
        {
            parts.Add(".editorconfig");
        }

        return $"已套用專案設定（{string.Join("；", parts)}）。";
    }
}

/// <summary>.csproj 的 Nullable 設定。</summary>
public enum NullableSetting
{
    Disable,
    Enable,
    Warnings,
    Annotations,
}

/// <summary>.csproj 的 <c>&lt;Using&gt;</c> 項目（全域 using）。</summary>
/// <param name="Namespace">命名空間或型別（Static 時）。</param>
/// <param name="Alias">別名；沒有時為 null。</param>
/// <param name="IsStatic">是否為 <c>using static</c>。</param>
public sealed record ProjectUsing(string Namespace, string? Alias = null, bool IsStatic = false);

/// <summary>
/// 從 .csproj 讀出的設定。只讀取沒有 Condition 的屬性與項目，且值不能含 MSBuild 屬性（<c>$(...)</c>，無法求值）；
/// 同一個屬性出現多次時以最後一個為準（與 MSBuild 相同）。沒有設定的項目為 null：可能定義在 Directory.Build.props，沿用預設。
/// </summary>
/// <param name="Sdk">專案 SDK，例如 Microsoft.NET.Sdk.Web（不含版本）。</param>
/// <param name="Nullable">Nullable 設定。</param>
/// <param name="ImplicitUsings">是否啟用隱含的全域 using。</param>
/// <param name="LangVersion">C# 語言版本，例如 12、latest、preview。</param>
/// <param name="Usings">加入的 <c>&lt;Using Include&gt;</c> 項目。</param>
/// <param name="RemovedUsings">移除的 <c>&lt;Using Remove&gt;</c> 命名空間。</param>
/// <param name="NoWarn">不回報的診斷編號（純數字會補上 CS，例如 1591 → CS1591）。</param>
public sealed partial record ProjectFileSettings(
    string? Sdk,
    NullableSetting? Nullable,
    bool? ImplicitUsings,
    string? LangVersion,
    IReadOnlyList<ProjectUsing> Usings,
    IReadOnlyList<string> RemovedUsings,
    IReadOnlyList<string> NoWarn)
{
    /// <summary>解析 .csproj；內容無效時擲出 <see cref="FormatException"/>，訊息說明原因（繁體中文）。</summary>
    public static ProjectFileSettings Parse(string xml) =>
        TryParse(xml, out var settings, out var error) ? settings : throw new FormatException(error);

    /// <summary>解析 .csproj。不處理 DTD 與外部實體，不讀取任何其他檔案。</summary>
    public static bool TryParse(string xml, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out ProjectFileSettings? settings, out string? error)
    {
        settings = null;
        XElement root;
        try
        {
            var readerSettings = new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null,
                IgnoreComments = true,
                IgnoreProcessingInstructions = true,
            };
            using var reader = XmlReader.Create(new StringReader(WithoutByteOrderMark(xml)), readerSettings);
            root = XElement.Load(reader);
        }
        catch (XmlException ex)
        {
            error = $"projectFile 不是有效的 XML（第 {ex.LineNumber} 行）。";
            return false;
        }

        if (root.Name.LocalName != "Project")
        {
            error = "projectFile 必須是 .csproj 檔（根元素為 Project）。";
            return false;
        }

        var sdk = SdkName((string?)root.Attribute("Sdk")) ??
                  SdkName(root.Elements().LastOrDefault(e => e.Name.LocalName == "Sdk" && !HasCondition(e)) is { } sdkElement ? (string?)sdkElement.Attribute("Name") : null);

        NullableSetting? nullable = null;
        bool? implicitUsings = null;
        string? langVersion = null;
        var noWarn = new List<string>();
        foreach (var property in Unconditional(root, "PropertyGroup").SelectMany(g => g.Elements()).Where(e => !HasCondition(e)))
        {
            var value = property.Value.Trim();
            switch (property.Name.LocalName)
            {
                case "NoWarn":
                    noWarn.AddRange(DiagnosticIds(value).Where(id => !noWarn.Contains(id)));
                    break;
                case "Nullable" when !IsEvaluated(value):
                    if (!Enum.TryParse<NullableSetting>(value, ignoreCase: true, out var parsed) || !Enum.IsDefined(parsed) || value.Any(char.IsDigit))
                    {
                        error = "projectFile 的 Nullable 只能是 enable、disable、warnings 或 annotations。";
                        return false;
                    }

                    nullable = parsed;
                    break;
                case "ImplicitUsings" when !IsEvaluated(value):
                    implicitUsings = value.ToLowerInvariant() switch
                    {
                        "enable" or "true" => true,
                        "disable" or "false" => false,
                        _ => null,
                    };
                    if (implicitUsings is null)
                    {
                        error = "projectFile 的 ImplicitUsings 只能是 enable、disable、true 或 false。";
                        return false;
                    }

                    break;
                case "LangVersion" when !IsEvaluated(value):
                    if (!LangVersionPattern().IsMatch(value))
                    {
                        error = "projectFile 的 LangVersion 格式不正確，例如 12、12.0、latest、preview。";
                        return false;
                    }

                    langVersion = value;
                    break;
            }
        }

        var usings = new List<ProjectUsing>();
        var removed = new List<string>();
        foreach (var item in Unconditional(root, "ItemGroup").SelectMany(g => g.Elements()).Where(e => e.Name.LocalName == "Using" && !HasCondition(e)))
        {
            var alias = ((string?)item.Attribute("Alias"))?.Trim();
            var isStatic = string.Equals(((string?)item.Attribute("Static"))?.Trim(), "true", StringComparison.OrdinalIgnoreCase);
            if (alias is { Length: > 0 } && !IdentifierPattern().IsMatch(alias))
            {
                error = $"projectFile 的 Using 別名「{alias}」不是有效的識別項。";
                return false;
            }

            foreach (var name in Split((string?)item.Attribute("Include")).Concat(Split((string?)item.Attribute("Remove"))).Where(n => !IsEvaluated(n)))
            {
                if (!NamespacePattern().IsMatch(name))
                {
                    error = $"projectFile 的 Using「{name}」不是有效的命名空間或型別名稱。";
                    return false;
                }
            }

            usings.AddRange(Split((string?)item.Attribute("Include")).Where(n => !IsEvaluated(n))
                .Select(name => new ProjectUsing(StripGlobal(name), alias is { Length: > 0 } ? alias : null, isStatic)));
            removed.AddRange(Split((string?)item.Attribute("Remove")).Where(n => !IsEvaluated(n)).Select(StripGlobal));
        }

        settings = new ProjectFileSettings(sdk, nullable, implicitUsings, langVersion, usings, removed, noWarn);
        error = null;
        return true;
    }

    /// <summary>摘要中列出的設定項目。</summary>
    public IReadOnlyList<string> DescribeItems()
    {
        List<string> items = [];
        if (Sdk is not null && Sdk != "Microsoft.NET.Sdk")
        {
            items.Add(Sdk);
        }

        if (Nullable is { } nullable)
        {
            items.Add($"Nullable {nullable.ToString().ToLowerInvariant()}");
        }

        if (ImplicitUsings is { } implicitUsings)
        {
            items.Add($"ImplicitUsings {(implicitUsings ? "enable" : "disable")}");
        }

        if (LangVersion is not null)
        {
            items.Add($"LangVersion {LangVersion}");
        }

        if (Usings.Count + RemovedUsings.Count > 0)
        {
            items.Add($"Using {Usings.Count + RemovedUsings.Count} 項");
        }

        if (NoWarn.Count > 0)
        {
            items.Add($"NoWarn {NoWarn.Count} 項");
        }

        return items;
    }

    /// <summary>去掉開頭的 BOM（Visual Studio 儲存的 .csproj 常有）：讀成字串後留在開頭的 U+FEFF 會讓 XML 解析失敗。</summary>
    public static string WithoutByteOrderMark(string text) => text.TrimStart('\uFEFF');

    private static IEnumerable<XElement> Unconditional(XElement root, string groupName) =>
        root.Elements().Where(e => e.Name.LocalName == groupName && !HasCondition(e));

    private static bool HasCondition(XElement element) => element.Attribute("Condition") is not null;

    /// <summary>值含有 MSBuild 屬性或項目參考，必須由 MSBuild 求值，無法得知實際的值。</summary>
    private static bool IsEvaluated(string value) => value.Contains("$(", StringComparison.Ordinal) || value.Contains("@(", StringComparison.Ordinal);

    private static string StripGlobal(string name) => name.StartsWith("global::", StringComparison.Ordinal) ? name["global::".Length..] : name;

    private static IEnumerable<string> Split(string? value) =>
        (value ?? string.Empty).Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    /// <summary>NoWarn 的診斷編號：以 ; 或 , 分隔，略過 $(NoWarn) 這類參考；純數字補上 CS 並補足 4 位數（618 → CS0618）。</summary>
    private static IEnumerable<string> DiagnosticIds(string value) =>
        value.Split([';', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(id => !IsEvaluated(id))
            .Select(id => id.All(char.IsAsciiDigit) ? $"CS{id.PadLeft(4, '0')}" : id.ToUpperInvariant())
            .Where(id => DiagnosticIdPattern().IsMatch(id))
            .Distinct(StringComparer.Ordinal);

    /// <summary>SDK 名稱：可能有多個（以 ; 分隔）或帶版本（Microsoft.NET.Sdk.Web/1.0），取第一個、去掉版本。</summary>
    private static string? SdkName(string? value) =>
        Split(value).FirstOrDefault() is { } first ? first.Split('/')[0].Trim() : null;

    [GeneratedRegex(@"^(default|latest|latestmajor|preview|iso-[12]|\d{1,2}(\.\d)?)$", RegexOptions.IgnoreCase)]
    private static partial Regex LangVersionPattern();

    [GeneratedRegex(@"^@?[A-Za-z_][A-Za-z0-9_]*$")]
    private static partial Regex IdentifierPattern();

    /// <summary>以 . 分隔的識別項，例如 System.Text.Json；可以加上 global:: 前置詞。</summary>
    [GeneratedRegex(@"^(global::)?@?[A-Za-z_][A-Za-z0-9_]*(\.@?[A-Za-z_][A-Za-z0-9_]*)*$")]
    private static partial Regex NamespacePattern();

    [GeneratedRegex(@"^[A-Z]{1,10}[0-9]{1,6}$")]
    private static partial Regex DiagnosticIdPattern();
}
