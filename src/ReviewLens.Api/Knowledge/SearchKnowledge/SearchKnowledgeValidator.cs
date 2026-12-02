using FastEndpoints;
using FluentValidation;

namespace ReviewLens.Api.Knowledge.SearchKnowledge;

public sealed class SearchKnowledgeValidator : Validator<SearchKnowledgeRequest>
{
    public const int MaxSourcePaths = 20;

    /// <summary>category、ruleId 各自最多幾個值。</summary>
    public const int MaxValuesPerFilter = 20;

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
        RuleFor(x => x.Category!.Length)
            .LessThanOrEqualTo(MaxValuesPerFilter)
            .When(x => x.Category is not null)
            .OverridePropertyName("category")
            .WithMessage($"category 最多 {MaxValuesPerFilter} 個。");
        RuleForEach(x => x.Category)
            .NotEmpty()
            .MaximumLength(100)
            .OverridePropertyName("category");
        RuleFor(x => x.RuleId!.Length)
            .LessThanOrEqualTo(MaxValuesPerFilter)
            .When(x => x.RuleId is not null)
            .OverridePropertyName("ruleId")
            .WithMessage($"ruleId 最多 {MaxValuesPerFilter} 個。");
        RuleForEach(x => x.RuleId)
            .Matches(@"^(?i:CA|IDE)\d{4}$")
            .OverridePropertyName("ruleId")
            .WithMessage("規則編號格式應為 CAxxxx 或 IDExxxx（不分大小寫）。");
        RuleForEach(x => x.Kind).IsInEnum().OverridePropertyName("kind");
        RuleForEach(x => x.Strength).IsInEnum().OverridePropertyName("strength");
        RuleFor(x => x.TargetFramework)
            .Matches(@"^net\d+\.\d+$")
            .When(x => !string.IsNullOrEmpty(x.TargetFramework))
            .WithMessage("目標框架格式應為 netX.Y，例如 net10.0。");
    }
}
