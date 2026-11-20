using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using OllamaSharp;
using ReviewLens.Application.Knowledge;
using ReviewLens.Application.Reviews;
using ReviewLens.Infrastructure.Database;
using ReviewLens.Infrastructure.Knowledge;
using ReviewLens.Infrastructure.Ollama;
using ReviewLens.Infrastructure.Reviews;

namespace ReviewLens.Infrastructure;

public static class DependencyInjection
{
    public const string ConnectionStringName = "ReviewLens";
    public const string PostgresHealthCheckName = "PostgreSQL";
    public const string OllamaHealthCheckName = "Ollama";

    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration) =>
        services
            .AddReviews()
            .AddKnowledge()
            .AddDatabase(configuration)
            .AddOllama(configuration);

    private static IServiceCollection AddReviews(this IServiceCollection services)
    {
        // 暫時使用記憶體儲存；接上 PostgreSQL 後替換這裡的註冊即可。
        services.AddSingleton<IReviewRepository, InMemoryReviewRepository>();
        return services;
    }

    private static IServiceCollection AddKnowledge(this IServiceCollection services)
    {
        services.AddSingleton<IDocumentChunker, MarkdownHeadingChunker>();

        // 暫時使用記憶體儲存與關鍵字檢索；接上 bge-m3 + pgvector 後替換這裡的註冊即可。
        services.AddSingleton<InMemoryKnowledgeStore>();
        services.AddSingleton<IKnowledgeRepository>(sp => sp.GetRequiredService<InMemoryKnowledgeStore>());
        services.AddSingleton<IKnowledgeRetriever>(sp => sp.GetRequiredService<InMemoryKnowledgeStore>());
        return services;
    }

    private static IServiceCollection AddDatabase(this IServiceCollection services, IConfiguration configuration)
    {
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

    private static IServiceCollection AddOllama(this IServiceCollection services, IConfiguration configuration)
    {
        var healthChecks = services.AddHealthChecks();

        // 沒有設定 Ollama:BaseUrl 時不註冊，/health 會顯示 NotConfigured。
        var options = configuration.GetSection(OllamaOptions.SectionName).Get<OllamaOptions>();
        if (string.IsNullOrWhiteSpace(options?.BaseUrl))
        {
            return services;
        }

        if (!Uri.TryCreate(options.BaseUrl, UriKind.Absolute, out var baseUri))
        {
            throw new InvalidOperationException($"Ollama:BaseUrl 不是有效的網址：{options.BaseUrl}");
        }

        services.AddSingleton(options);
        services.AddSingleton(_ => new OllamaApiClient(new HttpClient
        {
            BaseAddress = baseUri,
            Timeout = TimeSpan.FromSeconds(options.TimeoutSeconds),
        }));
        services.AddSingleton<IOllamaApiClient>(sp => sp.GetRequiredService<OllamaApiClient>());
        services.AddSingleton<IEmbeddingGenerator<string, Embedding<float>>>(sp => sp.GetRequiredService<OllamaApiClient>());
        services.AddSingleton<ITextEmbedder, OllamaTextEmbedder>();

        healthChecks.AddCheck<OllamaHealthCheck>(OllamaHealthCheckName, timeout: TimeSpan.FromSeconds(5));
        return services;
    }
}
