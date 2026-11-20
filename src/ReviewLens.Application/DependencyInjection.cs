using Microsoft.Extensions.DependencyInjection;
using ReviewLens.Application.Knowledge.ImportDocument;
using ReviewLens.Application.Knowledge.SearchKnowledge;
using ReviewLens.Application.Reviews.CreateReview;
using ReviewLens.Application.Reviews.GetReview;

namespace ReviewLens.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        services.AddSingleton(TimeProvider.System);

        // Reviews
        services.AddScoped<CreateReviewHandler>();
        services.AddScoped<GuidelineReferenceFinder>();
        services.AddScoped<CitationVerifier>();
        services.AddScoped<GetReviewHandler>();

        // Knowledge
        services.AddScoped<ImportDocumentHandler>();
        services.AddScoped<SearchKnowledgeHandler>();

        return services;
    }
}
