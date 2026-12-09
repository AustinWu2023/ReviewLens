namespace ReviewLens.Web.Reviews;

/// <summary>上傳的檔案種類。</summary>
public enum UploadKind
{
    /// <summary>要審查的 C# 檔案。</summary>
    Code,

    /// <summary>專案檔（.csproj），套用 Nullable、using 等設定。</summary>
    ProjectFile,

    /// <summary>.editorconfig，套用規則的嚴重程度。</summary>
    EditorConfig,

    /// <summary>不支援的檔案。</summary>
    Unsupported,
}

/// <summary>已讀取的上傳檔案。</summary>
/// <param name="Name">檔案名稱（不含路徑）。</param>
/// <param name="Content">檔案內容。</param>
public sealed record UploadedFile(string Name, string Content)
{
    public UploadKind Kind => ReviewUpload.Classify(Name);

    public int LineCount => Content.Length == 0 ? 0 : Content.Split('\n').Length;
}

/// <summary>
/// 一次 Review 要送出的檔案：最多 20 個 .cs 檔，以及選用的 .csproj 與 .editorconfig。
/// 送出前先在頁面上檢查 API 的上限，讓使用者不必等 API 回傳 400 才知道問題。
/// </summary>
/// <remarks>上限與 ReviewLens.Api 的 CreateReviewBatchValidator、ReviewInputRules 相同；API 調整時這裡要一起改。</remarks>
public sealed class ReviewUpload
{
    public const int MaxFiles = 20;
    public const int MaxCodeLength = 100_000;
    public const int MaxTotalCodeLength = 300_000;
    public const int MaxSettingsLength = 100_000;

    /// <summary>瀏覽器上傳的單一檔案大小上限（位元組）；UTF-8 的中文字最多 3 個位元組，讀取後再以字元數檢查。</summary>
    public const long MaxUploadBytes = 3 * MaxCodeLength + 3;

    public const string DefaultTargetFramework = "net10.0";

    private readonly List<UploadedFile> _codeFiles = [];

    public IReadOnlyList<UploadedFile> CodeFiles => _codeFiles;

    public UploadedFile? ProjectFile { get; private set; }

    public UploadedFile? EditorConfig { get; private set; }

    public int TotalCodeLength => _codeFiles.Sum(f => f.Content.Length);

    public bool IsEmpty => _codeFiles.Count == 0 && ProjectFile is null && EditorConfig is null;

    public static UploadKind Classify(string fileName)
    {
        if (fileName.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
        {
            return UploadKind.Code;
        }

        if (fileName.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase))
        {
            return UploadKind.ProjectFile;
        }

        // 有些系統下載後會變成「editorconfig」或「xxx.editorconfig」，一併接受。
        return fileName.Equals("editorconfig", StringComparison.OrdinalIgnoreCase) ||
               fileName.EndsWith(".editorconfig", StringComparison.OrdinalIgnoreCase)
            ? UploadKind.EditorConfig
            : UploadKind.Unsupported;
    }

    /// <summary>加入一個檔案，回傳給使用者看的訊息（成功加入時為 null）。同名的檔案以新的取代。</summary>
    public string? Add(UploadedFile file)
    {
        switch (file.Kind)
        {
            case UploadKind.Code:
                if (file.Content.Length > MaxCodeLength)
                {
                    return $"{file.Name} 超過 {MaxCodeLength:N0} 字元，無法審查。";
                }

                if (string.IsNullOrWhiteSpace(file.Content))
                {
                    return $"{file.Name} 是空的檔案，已略過。";
                }

                var existing = _codeFiles.FindIndex(f => string.Equals(f.Name, file.Name, StringComparison.OrdinalIgnoreCase));
                if (existing >= 0)
                {
                    _codeFiles[existing] = file;
                    return $"{file.Name} 已經在清單中，改用新選擇的檔案。";
                }

                if (_codeFiles.Count >= MaxFiles)
                {
                    return $"一次最多審查 {MaxFiles} 個 .cs 檔案，{file.Name} 未加入。";
                }

                _codeFiles.Add(file);
                return null;

            case UploadKind.ProjectFile:
            case UploadKind.EditorConfig:
                if (file.Content.Length > MaxSettingsLength)
                {
                    return $"{file.Name} 超過 {MaxSettingsLength:N0} 字元，無法套用。";
                }

                var replaced = file.Kind == UploadKind.ProjectFile ? ProjectFile : EditorConfig;
                if (file.Kind == UploadKind.ProjectFile)
                {
                    ProjectFile = file;
                }
                else
                {
                    EditorConfig = file;
                }

                return replaced is null ? null : $"只能套用一個{(file.Kind == UploadKind.ProjectFile ? " .csproj" : " .editorconfig")}，已改用 {file.Name}。";

            default:
                return $"{file.Name} 不是 .cs、.csproj 或 .editorconfig，已略過。";
        }
    }

    public void Remove(UploadedFile file)
    {
        if (ReferenceEquals(file, ProjectFile))
        {
            ProjectFile = null;
        }
        else if (ReferenceEquals(file, EditorConfig))
        {
            EditorConfig = null;
        }
        else
        {
            _codeFiles.Remove(file);
        }
    }

    public void Clear()
    {
        _codeFiles.Clear();
        ProjectFile = null;
        EditorConfig = null;
    }

    /// <summary>送出前的檢查；沒有問題時回傳空清單。</summary>
    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        if (_codeFiles.Count == 0)
        {
            errors.Add("請至少選擇一個 .cs 檔案。");
        }

        if (TotalCodeLength > MaxTotalCodeLength)
        {
            errors.Add($"所有 .cs 檔案合計 {TotalCodeLength:N0} 字元，超過一次 {MaxTotalCodeLength:N0} 字元的上限，請移除部分檔案。");
        }

        return errors;
    }

    /// <param name="additionalFindings">是否開啟 AI 規範檢查；一律明確送出，不沿用 API 的設定，結果才與畫面上的選擇一致。</param>
    public ReviewBatchRequest ToRequest(string? targetFramework, bool additionalFindings = false) => new(
        _codeFiles.Select(f => new ReviewFileRequest(f.Name, f.Content)).ToList(),
        string.IsNullOrWhiteSpace(targetFramework) ? DefaultTargetFramework : targetFramework,
        ProjectFile?.Content,
        EditorConfig?.Content,
        additionalFindings);
}
