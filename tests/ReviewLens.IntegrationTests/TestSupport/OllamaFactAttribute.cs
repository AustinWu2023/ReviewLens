namespace ReviewLens.IntegrationTests.TestSupport;

/// <summary>
/// 需要本機 Ollama 的測試。偵測不到 Ollama 時自動略過（例如 CI），
/// 可用環境變數 REVIEWLENS_TEST_OLLAMA_URL 指定其他位址。
/// </summary>
public sealed class OllamaFactAttribute : FactAttribute
{
    public static readonly string BaseUrl =
        Environment.GetEnvironmentVariable("REVIEWLENS_TEST_OLLAMA_URL") ?? "http://localhost:11434";

    private static readonly Lazy<bool> IsAvailable = new(() =>
    {
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(2) };
            return http.GetAsync($"{BaseUrl}/api/version").GetAwaiter().GetResult().IsSuccessStatusCode;
        }
        catch (Exception)
        {
            return false;
        }
    });

    public OllamaFactAttribute()
    {
        if (!IsAvailable.Value)
        {
            Skip = $"偵測不到 Ollama（{BaseUrl}），略過。";
        }
    }
}
