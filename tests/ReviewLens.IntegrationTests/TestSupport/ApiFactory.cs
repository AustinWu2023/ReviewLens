using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using ReviewLens.Application.Knowledge;
using ReviewLens.Application.Reviews;

namespace ReviewLens.IntegrationTests.TestSupport;

/// <summary>
/// 使用 Testing 環境啟動 API，不載入 appsettings.Development.json，
/// 因此不連線本機 PostgreSQL 與 Ollama，CI 上也能執行。
/// </summary>
public class ApiFactory : WebApplicationFactory<Program>
{
    private readonly IReadOnlyDictionary<string, string> _settings;

    public ApiFactory()
        : this(new Dictionary<string, string>())
    {
    }

    /// <summary>給子類別覆寫設定；保持 protected，讓 xUnit fixture 只看到一個公開建構式。</summary>
    protected ApiFactory(IReadOnlyDictionary<string, string> settings) => _settings = settings;

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        foreach (var (key, value) in _settings)
        {
            builder.UseSetting(key, value);
        }
    }
}

/// <summary>連線字串指向不存在的資料庫，用來驗證 /health 的 Unhealthy 行為。</summary>
public sealed class UnreachableDatabaseApiFactory() : ApiFactory(new Dictionary<string, string>
{
    ["ConnectionStrings:ReviewLens"] = "Host=127.0.0.1;Port=1;Database=none;Username=none;Password=none;Timeout=2",
});

/// <summary>允許 Review 回傳除錯資訊（<c>Reviews:AllowDebug</c>）。</summary>
public sealed class DebugApiFactory() : ApiFactory(new Dictionary<string, string>
{
    ["Reviews:AllowDebug"] = "true",
});

/// <summary>Ollama 位址指向沒有服務的連接埠，用來驗證 /health 的 Unhealthy 行為。</summary>
public sealed class UnreachableOllamaApiFactory() : ApiFactory(new Dictionary<string, string>
{
    ["Ollama:BaseUrl"] = "http://127.0.0.1:1",
});

/// <summary>連線本機 Ollama；搭配 <see cref="OllamaFactAttribute"/>，沒有 Ollama 時測試會略過。</summary>
public sealed class LocalOllamaApiFactory(string? chatModel = null, bool allowDebug = false) : ApiFactory(BuildSettings(chatModel, allowDebug))
{
    private static Dictionary<string, string> BuildSettings(string? chatModel, bool allowDebug)
    {
        var settings = new Dictionary<string, string> { ["Ollama:BaseUrl"] = OllamaFactAttribute.BaseUrl };
        if (chatModel is not null)
        {
            settings["Ollama:ChatModel"] = chatModel;
        }

        if (allowDebug)
        {
            settings["Reviews:AllowDebug"] = "true";
        }

        return settings;
    }
}

/// <summary>
/// 連線 reviewlens_test 資料庫（由 <see cref="PostgresDatabaseFixture"/> 建立）。
/// 以 <see cref="FakeTextEmbedder"/> 取代 Ollama，所以知識庫會使用 pgvector，但不需要啟動 Ollama。
/// </summary>
public sealed class PostgresApiFactory() : ApiFactory(new Dictionary<string, string>
{
    ["ConnectionStrings:ReviewLens"] = PostgresFactAttribute.ConnectionString,

    // 需要設定 Ollama 才會啟用 pgvector；實際的 ITextEmbedder 會在下面換成假的。
    ["Ollama:BaseUrl"] = "http://127.0.0.1:1",
})
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<ITextEmbedder>();
            services.AddSingleton<ITextEmbedder, FakeTextEmbedder>();

            // 資料庫測試不呼叫 LLM，結果才會固定。
            services.RemoveAll<IReviewAdvisor>();
        });
    }
}
