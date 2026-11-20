using Microsoft.Extensions.DependencyInjection;
using ReviewLens.Application.Knowledge;
using ReviewLens.Application.Reviews;

namespace ReviewLens.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        services.AddSingleton(TimeProvider.System);
        services.AddScoped<ReviewService>();
        services.AddScoped<KnowledgeService>();
        return services;
    }
}
