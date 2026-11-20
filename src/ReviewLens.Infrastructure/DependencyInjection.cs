using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using ReviewLens.Application.Abstractions;
using ReviewLens.Infrastructure.Documentation;
using ReviewLens.Infrastructure.InMemory;
using ReviewLens.Infrastructure.Persistence;

namespace ReviewLens.Infrastructure;

public static class DependencyInjection
{
    public const string ConnectionStringName = "ReviewLens";
    public const string PostgresHealthCheckName = "PostgreSQL";

    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddSingleton<IDocumentChunker, MarkdownHeadingChunker>();

        // 暫時使用記憶體儲存；接上 PostgreSQL + pgvector 後替換這裡的註冊即可。
        services.AddSingleton<IReviewRepository, InMemoryReviewRepository>();
        services.AddSingleton<InMemoryKnowledgeStore>();
        services.AddSingleton<IKnowledgeRepository>(sp => sp.GetRequiredService<InMemoryKnowledgeStore>());
        services.AddSingleton<IKnowledgeRetriever>(sp => sp.GetRequiredService<InMemoryKnowledgeStore>());

        var healthChecks = services.AddHealthChecks();

        // 沒有設定連線字串時不註冊，/health 會顯示 NotConfigured。
        var connectionString = configuration.GetConnectionString(ConnectionStringName);
        if (!string.IsNullOrWhiteSpace(connectionString))
        {
            services.AddSingleton(_ => NpgsqlDataSource.Create(connectionString));
            healthChecks.AddCheck<PostgresHealthCheck>(PostgresHealthCheckName, timeout: TimeSpan.FromSeconds(5));
        }

        return services;
    }
}
