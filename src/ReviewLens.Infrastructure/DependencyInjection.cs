using Microsoft.Extensions.DependencyInjection;
using ReviewLens.Application.Abstractions;
using ReviewLens.Infrastructure.Documentation;
using ReviewLens.Infrastructure.InMemory;

namespace ReviewLens.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services)
    {
        services.AddSingleton<IDocumentChunker, MarkdownHeadingChunker>();

        // 暫時使用記憶體儲存；接上 PostgreSQL + pgvector 後替換這裡的註冊即可。
        services.AddSingleton<IReviewRepository, InMemoryReviewRepository>();
        services.AddSingleton<InMemoryKnowledgeStore>();
        services.AddSingleton<IKnowledgeRepository>(sp => sp.GetRequiredService<InMemoryKnowledgeStore>());
        services.AddSingleton<IKnowledgeRetriever>(sp => sp.GetRequiredService<InMemoryKnowledgeStore>());

        return services;
    }
}
