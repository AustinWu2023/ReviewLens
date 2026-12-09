using System.Text.RegularExpressions;
using FluentValidation;
using ReviewLens.Api.Reviews.CreateReview;
using ReviewLens.Application.Reviews;

namespace ReviewLens.Api.Reviews;

/// <summary>要審查的單一檔案；單檔請求本身、與多檔請求中的每個檔案都是。</summary>
public interface IReviewFileInput
{
    string FileName { get; }

    string Code { get; }

    IReadOnlyList<ChangedLineRange>? ChangedLines { get; }
}

/// <summary>單一檔案的輸入規則；單檔與多檔 Review 共用，兩者的檢查與錯誤訊息一致。</summary>
public sealed class ReviewFileRules<T> : AbstractValidator<T>
    where T : IReviewFileInput
{
    public ReviewFileRules()
    {
        RuleFor(x => x.FileName)
            .NotEmpty()
            .MaximumLength(260)
            .Must(name => !name.Contains('/') && !name.Contains('\\'))
            .WithMessage("檔案名稱不可包含路徑。")
            .Must(name => name.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
            .WithMessage("僅支援 .cs 檔案。");

        RuleFor(x => x.Code)
            .NotEmpty()
            .MaximumLength(ReviewInputRules.MaxCodeLength);

        When(x => x.ChangedLines is not null, () =>
        {
            RuleFor(x => x.ChangedLines)
                .NotEmpty()
                .WithMessage("changedLines 不可為空陣列；要審查整個檔案時請省略這個欄位。")
                .Must(ranges => ranges!.Count <= ReviewInputRules.MaxChangedLineRanges)
                .WithMessage($"changedLines 最多 {ReviewInputRules.MaxChangedLineRanges} 段。");

            RuleForEach(x => x.ChangedLines).SetValidator(input => new ChangedLineRangeValidator(ReviewInputRules.LineCount(input.Code)));
        });
    }
}

/// <summary>選用的專案設定：.csproj 與 .editorconfig 的內容（單檔與多檔 Review 共用）。</summary>
public interface IProjectSettingsInput
{
    string? ProjectFile { get; }

    string? EditorConfig { get; }
}

/// <summary>專案設定的規則：長度上限，以及 .csproj 必須是可解析的 MSBuild 專案檔。</summary>
public sealed class ProjectSettingsRules<T> : AbstractValidator<T>
    where T : IProjectSettingsInput
{
    public ProjectSettingsRules()
    {
        RuleFor(x => x.ProjectFile)
            .MaximumLength(ReviewInputRules.MaxSettingsLength)
            .Custom((projectFile, context) =>
            {
                if (!string.IsNullOrWhiteSpace(projectFile) && projectFile.Length <= ReviewInputRules.MaxSettingsLength &&
                    !ProjectFileSettings.TryParse(projectFile, out _, out var error))
                {
                    context.AddFailure(error);
                }
            });

        RuleFor(x => x.EditorConfig)
            .MaximumLength(ReviewInputRules.MaxSettingsLength);
    }
}

public static partial class ReviewInputRules
{
    /// <summary>.csproj 與 .editorconfig 各自的長度上限。</summary>
    public const int MaxSettingsLength = 100_000;

    /// <summary>單一檔案的程式碼長度上限。</summary>
    public const int MaxCodeLength = 100_000;

    public const int MaxChangedLineRanges = 1000;

    public const string TargetFrameworkMessage = "目標框架格式應為 netX.Y，例如 net10.0。";

    /// <summary>沒有指定，或格式為 netX.Y。</summary>
    public static bool IsValidTargetFramework(string? targetFramework) =>
        string.IsNullOrEmpty(targetFramework) || TargetFrameworkPattern().IsMatch(targetFramework);

    /// <summary>程式碼的行數（以 \n 分行，與 Roslyn 的行號一致）。</summary>
    public static int LineCount(string? code) => string.IsNullOrEmpty(code) ? 0 : code.Split('\n').Length;

    [GeneratedRegex(@"^net\d+\.\d+$")]
    private static partial Regex TargetFrameworkPattern();
}
