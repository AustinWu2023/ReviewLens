using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ReviewLens.IntegrationTests.TestSupport;

namespace ReviewLens.IntegrationTests.Reviews;

/// <summary>LLM 建議：連不上 Ollama 時仍回傳 Roslyn 結果；有本機 Ollama 時以真正的 qwen 產生建議。</summary>
public sealed class ReviewAdviceTests
{
    private static readonly object AsyncVoidCode = new
    {
        fileName = "Handler.cs",
        code = "public class Handler\n{\n    public async void Run()\n    {\n        await Task.Delay(1);\n    }\n}\n",
    };

    [Fact]
    public async Task UnreachableOllama_StillReturnsRoslynFindings()
    {
        await using var factory = new UnreachableOllamaApiFactory();

        var response = await factory.CreateClient().PostAsJsonAsync("/api/reviews", AsyncVoidCode);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Completed", json.GetProperty("status").GetString());
        Assert.Contains(json.GetProperty("findings").EnumerateArray(), f => f.GetProperty("diagnosticId").GetString() == "RL0001");
        Assert.Equal(JsonValueKind.Null, json.GetProperty("modelName").ValueKind);
        Assert.Contains("呼叫失敗（逾時或無法連線）", json.GetProperty("summary").GetString());
    }

    [Theory]
    [InlineData(true, "沒有檢索到相關的官方規範，因此沒有進行 AI 規範檢查。")]
    [InlineData(false, "沒有已確認診斷，不需 AI 提供改善建議。")]
    public async Task AdditionalFindings_InRequest_DecidesWhetherCleanCodeIsSentToTheModel(bool additionalFindings, string expectedNote)
    {
        await using var factory = new UnreachableOllamaApiFactory();

        // 乾淨的程式碼沒有 Roslyn 診斷：關閉時不需要 AI；開啟時會先檢索官方規範（測試環境的知識庫是空的，因此摘要照實註明沒有進行檢查）。
        var response = await factory.CreateClient().PostAsJsonAsync("/api/reviews/batch", new
        {
            files = new[] { new { fileName = "Clean.cs", code = "namespace Shop;\n\npublic sealed class Clean\n{\n}\n" } },
            additionalFindings,
        });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var review = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("reviews")[0];
        Assert.Empty(review.GetProperty("findings").EnumerateArray());
        Assert.Contains(expectedNote, review.GetProperty("summary").GetString());
    }

    [OllamaFact]
    public async Task LocalOllama_AddsDeterministicNoteAndSuggestionForEveryDiagnostic()
    {
        await using var factory = new LocalOllamaApiFactory();

        var response = await factory.CreateClient().PostAsJsonAsync("/api/reviews", AsyncVoidCode);

        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("qwen3.6:35b-a3b", json.GetProperty("modelName").GetString());
        Assert.Contains("AI（qwen3.6:35b-a3b）已為", json.GetProperty("summary").GetString());

        // JSON Schema 強制每個診斷都要有建議；預設不允許額外問題，因此全部都是 Roslyn 診斷。
        var findings = json.GetProperty("findings").EnumerateArray().ToList();
        Assert.NotEmpty(findings);
        Assert.All(findings, f =>
        {
            Assert.Equal("RoslynConfirmed", f.GetProperty("source").GetString());
            Assert.False(string.IsNullOrWhiteSpace(f.GetProperty("suggestion").GetString()));
        });
    }

    [OllamaFact]
    public async Task LocalOllama_WithDebug_RecordsThatAdviceWasRequested()
    {
        await using var factory = new LocalOllamaApiFactory(allowDebug: true);

        var response = await factory.CreateClient().PostAsJsonAsync("/api/reviews?debug=true", AsyncVoidCode);

        var debug = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("debug");
        Assert.True(debug.GetProperty("adviceRequested").GetBoolean());
    }
}
