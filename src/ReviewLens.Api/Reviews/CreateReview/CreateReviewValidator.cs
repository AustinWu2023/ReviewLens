using FastEndpoints;
using FluentValidation;

namespace ReviewLens.Api.Reviews.CreateReview;

public sealed class CreateReviewValidator : Validator<CreateReviewRequest>
{
    public const int MaxCodeLength = 100_000;

    public const int MaxChangedLineRanges = 1000;

    public CreateReviewValidator()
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
            .MaximumLength(MaxCodeLength);

        RuleFor(x => x.TargetFramework)
            .Matches(@"^net\d+\.\d+$")
            .When(x => !string.IsNullOrEmpty(x.TargetFramework))
            .WithMessage("目標框架格式應為 netX.Y，例如 net10.0。");

        RuleFor(x => x.Format)
            .IsInEnum()
            .WithMessage("format 只能是 json 或 html。");

        RuleFor(x => x.Debug)
            .Equal(false)
            .When(x => x.Format == ReviewFormat.Html)
            .WithMessage("debug 只支援 JSON 格式（format=json）。");

        When(x => x.ChangedLines is not null, () =>
        {
            RuleFor(x => x.ChangedLines)
                .NotEmpty()
                .WithMessage("changedLines 不可為空陣列；要審查整個檔案時請省略這個欄位。")
                .Must(ranges => ranges!.Count <= MaxChangedLineRanges)
                .WithMessage($"changedLines 最多 {MaxChangedLineRanges} 段。");

            RuleForEach(x => x.ChangedLines).SetValidator(request => new ChangedLineRangeValidator(LineCount(request.Code)));
        });
    }

    private static int LineCount(string? code) => string.IsNullOrEmpty(code) ? 0 : code.Split('\n').Length;
}

/// <summary>單一異動範圍：從 1 開始、結束不小於起始、不超過程式碼的行數。</summary>
public sealed class ChangedLineRangeValidator : AbstractValidator<ChangedLineRange>
{
    public ChangedLineRangeValidator(int lineCount)
    {
        RuleFor(r => r.Start).GreaterThanOrEqualTo(1).WithMessage("起始行號必須大於或等於 1。");
        RuleFor(r => r.End)
            .GreaterThanOrEqualTo(r => r.Start).WithMessage("結束行號不可小於起始行號。")
            .LessThanOrEqualTo(lineCount).WithMessage($"結束行號超過程式碼的行數（{lineCount} 行）。");
    }
}
