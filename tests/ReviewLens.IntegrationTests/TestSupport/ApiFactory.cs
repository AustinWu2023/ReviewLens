using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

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

/// <summary>Ollama 位址指向沒有服務的連接埠，用來驗證 /health 的 Unhealthy 行為。</summary>
public sealed class UnreachableOllamaApiFactory() : ApiFactory(new Dictionary<string, string>
{
    ["Ollama:BaseUrl"] = "http://127.0.0.1:1",
});

/// <summary>連線本機 Ollama；搭配 <see cref="OllamaFactAttribute"/>，沒有 Ollama 時測試會略過。</summary>
public sealed class LocalOllamaApiFactory(string? chatModel = null) : ApiFactory(BuildSettings(chatModel))
{
    private static Dictionary<string, string> BuildSettings(string? chatModel)
    {
        var settings = new Dictionary<string, string> { ["Ollama:BaseUrl"] = OllamaFactAttribute.BaseUrl };
        if (chatModel is not null)
        {
            settings["Ollama:ChatModel"] = chatModel;
        }

        return settings;
    }
}
