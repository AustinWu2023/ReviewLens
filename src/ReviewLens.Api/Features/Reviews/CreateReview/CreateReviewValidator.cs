using FastEndpoints;
using FluentValidation;

namespace ReviewLens.Api.Features.Reviews.CreateReview;

public sealed class CreateReviewValidator : Validator<CreateReviewRequest>
{
    public const int MaxCodeLength = 100_000;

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
    }
}
