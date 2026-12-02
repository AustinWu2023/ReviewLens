using FastEndpoints;
using FluentValidation;

namespace ReviewLens.Api.Knowledge.ImportDocument;

public sealed class ImportDocumentValidator : Validator<ImportDocumentRequest>
{
    public const int MaxContentLength = 1_000_000;

    public ImportDocumentValidator()
    {
        RuleFor(x => x.Title).NotEmpty().MaximumLength(500);

        RuleFor(x => x.SourceUrl)
            .NotEmpty()
            .MaximumLength(2000)
            .Must(url => Uri.TryCreate(url, UriKind.Absolute, out var uri) &&
                         (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp))
            .WithMessage("來源必須是完整的 http(s) URL。");

        RuleFor(x => x.Content).NotEmpty().MaximumLength(MaxContentLength);

        RuleFor(x => x.SourcePath).NotEmpty().MaximumLength(1000);
        RuleFor(x => x.SourceRevision).NotEmpty().MaximumLength(200);
        RuleFor(x => x.Category).MaximumLength(100);

        RuleFor(x => x.RuleId)
            .Matches(@"^(CA|IDE)\d{4}$")
            .When(x => !string.IsNullOrEmpty(x.RuleId))
            .WithMessage("規則編號格式應為 CAxxxx 或 IDExxxx。");

        RuleFor(x => x.TargetFramework)
            .Matches(@"^net\d+\.\d+$")
            .When(x => !string.IsNullOrEmpty(x.TargetFramework))
            .WithMessage("目標框架格式應為 netX.Y，例如 net9.0。");

        RuleFor(x => x.Kind).IsInEnum();

        RuleFor(x => x.RuleId)
            .NotEmpty()
            .When(x => x.Kind == GuidelineKind.AnalyzerRule)
            .WithMessage("AnalyzerRule 必須有規則編號。");
        RuleFor(x => x.RuleId)
            .Empty()
            .When(x => x.Kind is GuidelineKind.DesignGuideline or GuidelineKind.CodingStyle)
            .WithMessage("只有 AnalyzerRule 可以有規則編號。");
    }
}
