using ReviewLens.Domain.Common;

namespace ReviewLens.Domain.Reviews;

/// <summary>要審查的 C# 檔案名稱：必須是 .cs 檔，且不可包含路徑。</summary>
public sealed record SourceFileName
{
    public const int MaxLength = 260;

    private SourceFileName(string value) => Value = value;

    public string Value { get; }

    public static SourceFileName Create(string value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > MaxLength)
        {
            throw new DomainException($"檔案名稱不可為空，且長度不可超過 {MaxLength}。");
        }

        if (value.Contains('/') || value.Contains('\\'))
        {
            throw new DomainException("檔案名稱不可包含路徑。");
        }

        if (!value.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
        {
            throw new DomainException("僅支援 .cs 檔案。");
        }

        return new SourceFileName(value);
    }

    public override string ToString() => Value;
}
