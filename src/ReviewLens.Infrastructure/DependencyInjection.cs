using Microsoft.EntityFrameworkCore;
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
using ReviewLens.Infrastructure.Reviews.Advice;
using ReviewLens.Infrastructure.Reviews.Analysis;

namespace ReviewLens.Infrastructure;

/// <summary>
/// 依設定決定儲存方式：
/// <list type="bullet">
/// <item>Reviews：有 PostgreSQL 連線字串時存進資料庫，否則存在記憶體。</item>
/// <item>Knowledge：PostgreSQL 與 Ollama 都有設定時使用 pgvector 向量檢索（也支援全文檢索與混合檢索），否則使用記憶體 + 關鍵字比對。</item>
/// </list>
/// </summary>
public static class DependencyInjection
{
    public const string ConnectionStringName = "ReviewLens";
    public const string MigrateOnStartupKey = "Database:MigrateOnStartup";
    public const string SourcesFileKey = "Knowledge:SourcesFile";
    public const string PostgresHealthCheckName = "PostgreSQL";
    public const string OllamaHealthCheckName = "Ollama";

    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddHealthChecks();
        services.AddSingleton<IDocumentChunker, MarkdownHeadingChunker>();
        services.AddSingleton<IKnowledgeSourceCatalog>(_ =>
            JsonKnowledgeSourceCatalog.Load(configuration[SourcesFileKey] ?? JsonKnowledgeSourceCatalog.DefaultPath));

        var connectionString = configuration.GetConnectionString(ConnectionStringName);
        var hasDatabase = !string.IsNullOrWhiteSpace(connectionString);
        var ollamaOptions = configuration.GetSection(OllamaOptions.SectionName).Get<OllamaOptions>();
        var hasOllama = !string.IsNullOrWhiteSpace(ollamaOptions?.BaseUrl);

        if (hasDatabase)
        {
            services.AddDatabase(connectionString!);
        }

        if (hasOllama)
        {
            services.AddOllama(ollamaOptions!);
        }

        services.AddReviews(hasDatabase);
        services.AddKnowledge(hasDatabase && hasOllama, ollamaOptions);
        return services;
    }

    /// <summary>設定 <c>Database:MigrateOnStartup=true</c> 時，啟動前套用尚未執行的 Migration。</summary>
    public static async Task MigrateDatabaseAsync(this IServiceProvider services, IConfiguration configuration, CancellationToken cancellationToken = default)
    {
        if (!configuration.GetValue<bool>(MigrateOnStartupKey) ||
            string.IsNullOrWhiteSpace(configuration.GetConnectionString(ConnectionStringName)))
        {
            return;
        }

        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ReviewLensDbContext>();
        await db.Database.MigrateAsync(cancellationToken);

        // 新建立的 vector 型別需要重新載入，同一個連線池才認得。
        var dataSource = scope.ServiceProvider.GetRequiredService<NpgsqlDataSource>();
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await connection.ReloadTypesAsync(cancellationToken);
    }

    private static void AddDatabase(this IServiceCollection services, string connectionString)
    {
        services.AddSingleton(_ => ReviewLensDbContextOptions.CreateDataSource(connectionString));
        services.AddDbContext<ReviewLensDbContext>((sp, options) =>
            ReviewLensDbContextOptions.Configure(options, sp.GetRequiredService<NpgsqlDataSource>()));
        services.AddHealthChecks().AddCheck<PostgresHealthCheck>(PostgresHealthCheckName, timeout: TimeSpan.FromSeconds(5));
    }

    private static void AddOllama(this IServiceCollection services, OllamaOptions options)
    {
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
        services.AddSingleton<IChatClient>(sp => sp.GetRequiredService<OllamaApiClient>());
        services.AddSingleton<IReviewAdvisor, OllamaReviewAdvisor>();
        if (options.SelectGuidelines)
        {
            services.AddSingleton<IGuidelineSelector, OllamaGuidelineSelector>();
        }

        services.AddHealthChecks().AddCheck<OllamaHealthCheck>(OllamaHealthCheckName, timeout: TimeSpan.FromSeconds(5));
    }

    private static void AddReviews(this IServiceCollection services, bool useDatabase)
    {
        // 分析器與參考元件在第一次分析時載入後重複使用。
        services.AddSingleton<ICodeAnalyzer, RoslynCodeAnalyzer>();
        services.AddSingleton<ISuggestionCodeVerifier, RoslynSuggestionCodeVerifier>();
        services.AddSingleton<IGuidelineQueryBuilder, RoslynGuidelineQueryBuilder>();

        if (useDatabase)
        {
            services.AddScoped<IReviewRepository, PostgresReviewRepository>();
        }
        else
        {
            services.AddSingleton<IReviewRepository, InMemoryReviewRepository>();
        }
    }

    private static void AddKnowledge(this IServiceCollection services, bool useVectorStore, OllamaOptions? ollamaOptions)
    {
        if (useVectorStore)
        {
            // 資料表的向量欄位維度固定，模型輸出不同維度時要先改 Migration。
            if (ollamaOptions!.EmbeddingDimensions != KnowledgeChunkConfiguration.EmbeddingDimensions)
            {
                throw new InvalidOperationException(
                    $"Ollama:EmbeddingDimensions（{ollamaOptions.EmbeddingDimensions}）與資料表的 vector({KnowledgeChunkConfiguration.EmbeddingDimensions}) 不一致。");
            }

            services.AddScoped<IKnowledgeRepository, PostgresKnowledgeRepository>();
            services.AddScoped<PostgresKnowledgeRetriever>();
            services.AddScoped<IKnowledgeRetriever>(sp => sp.GetRequiredService<PostgresKnowledgeRetriever>());
            services.AddScoped<IGuidelineSectionCatalog>(sp => sp.GetRequiredService<PostgresKnowledgeRetriever>());
            return;
        }

        services.AddSingleton<InMemoryKnowledgeStore>();
        services.AddSingleton<IKnowledgeRepository>(sp => sp.GetRequiredService<InMemoryKnowledgeStore>());
        services.AddSingleton<IKnowledgeRetriever>(sp => sp.GetRequiredService<InMemoryKnowledgeStore>());
        services.AddSingleton<IGuidelineSectionCatalog>(sp => sp.GetRequiredService<InMemoryKnowledgeStore>());
    }
}
