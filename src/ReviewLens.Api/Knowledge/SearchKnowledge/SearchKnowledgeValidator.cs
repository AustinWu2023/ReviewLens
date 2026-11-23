using FastEndpoints;
using FluentValidation;

namespace ReviewLens.Api.Knowledge.SearchKnowledge;

public sealed class SearchKnowledgeValidator : Validator<SearchKnowledgeRequest>
{
    public const int MaxSourcePaths = 20;

    public SearchKnowledgeValidator()
    {
        RuleFor(x => x.Query).NotEmpty().MaximumLength(500);
        RuleFor(x => x.TopK).InclusiveBetween(1, 20);
        RuleFor(x => x.Mode).IsInEnum();
        RuleFor(x => x.SourcePath!.Length)
            .LessThanOrEqualTo(MaxSourcePaths)
            .When(x => x.SourcePath is not null)
            .OverridePropertyName("sourcePath")
            .WithMessage($"sourcePath 最多 {MaxSourcePaths} 個。");
        RuleForEach(x => x.SourcePath)
            .NotEmpty()
            .MaximumLength(1000)
            .OverridePropertyName("sourcePath");
    }
}
