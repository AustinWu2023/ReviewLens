using FastEndpoints;
using FluentValidation;

namespace ReviewLens.Api.Reviews.CreateReview;

public sealed class CreateReviewValidator : Validator<CreateReviewRequest>
{
    public CreateReviewValidator()
    {
        Include(new ReviewFileRules<CreateReviewRequest>());
        Include(new ProjectSettingsRules<CreateReviewRequest>());

        RuleFor(x => x.TargetFramework)
            .Must(ReviewInputRules.IsValidTargetFramework)
            .WithMessage(ReviewInputRules.TargetFrameworkMessage);

        RuleFor(x => x.Format)
            .IsInEnum()
            .WithMessage("format 只能是 json 或 html。");

        RuleFor(x => x.Debug)
            .Equal(false)
            .When(x => x.Format == ReviewFormat.Html)
            .WithMessage("debug 只支援 JSON 格式（format=json）。");
    }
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
