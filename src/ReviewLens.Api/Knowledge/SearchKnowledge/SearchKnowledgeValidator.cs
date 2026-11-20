using FastEndpoints;
using FluentValidation;

namespace ReviewLens.Api.Knowledge.SearchKnowledge;

public sealed class SearchKnowledgeValidator : Validator<SearchKnowledgeRequest>
{
    public SearchKnowledgeValidator()
    {
        RuleFor(x => x.Query).NotEmpty().MaximumLength(500);
        RuleFor(x => x.TopK).InclusiveBetween(1, 20);
        RuleFor(x => x.Mode).IsInEnum();
    }
}
