using System.Text.Json;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;
using ReviewLens.Application.Knowledge;
using ReviewLens.Application.Reviews;
using ReviewLens.Infrastructure.Ollama;
using ReviewLens.Infrastructure.Reviews.Advice;
using DomainSeverity = ReviewLens.Domain.Reviews.FindingSeverity;

namespace ReviewLens.UnitTests.Reviews;

public sealed class OllamaReviewAdvisorTests
{
    private static readonly ReviewAdviceRequest Request = new(
        "A.cs",
        "public class A\n{\n}",
        [new LabeledDiagnostic("D1", new CodeDiagnostic("RL1002", "t", "Type 'a' should use PascalCase", DomainSeverity.Warning, 1, 1, "Naming", []))],
        [new LabeledEvidence("E1", new KnowledgeSearchHit(Guid.NewGuid(), Guid.NewGuid(), "Naming", "Rules", new string('x', 2000), "https://x", null, 1))]);

    [Fact]
    public void Parse_ReadsJson_AndToleratesCodeFences()
    {
        var advice = OllamaReviewAdvisor.Parse("""
            ```json
            {"diagnosticSuggestions":[{"diagnostic":"D1","suggestion":"改名"}],
             "findings":[{"startLine":2,"endLine":3,"severity":"Info","category":"Design","message":"m","suggestion":"s","evidence":["E1"]}]}
            ```
            """);

        Assert.Equal("D1", Assert.Single(advice.DiagnosticSuggestions).DiagnosticLabel);
        Assert.Equal(["E1"], Assert.Single(advice.Findings).EvidenceLabels);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("null")]
    public void Parse_InvalidJson_Throws(string text) =>
        Assert.Throws<ReviewAdviceFormatException>(() => OllamaReviewAdvisor.Parse(text));

    [Fact]
    public void Schema_ForcesOneSuggestionPerDiagnostic_AndDisablesFindings()
    {
        var schema = OllamaReviewAdvisor.BuildSchema(diagnosticCount: 3, allowFindings: false).GetProperty("properties");

        var suggestions = schema.GetProperty("diagnosticSuggestions");
        Assert.Equal(3, suggestions.GetProperty("minItems").GetInt32());
        Assert.Equal(3, suggestions.GetProperty("maxItems").GetInt32());
        Assert.Equal(["D1", "D2", "D3"], suggestions.GetProperty("items").GetProperty("properties").GetProperty("diagnostic").GetProperty("enum").EnumerateArray().Select(e => e.GetString()));
        Assert.Equal(0, schema.GetProperty("findings").GetProperty("maxItems").GetInt32());
        Assert.False(schema.TryGetProperty("summary", out _));
    }

    [Fact]
    public async Task AdviseAsync_SendsNumberedCodeAndLabels_AndNormalizesTerms()
    {
        var chat = new FakeChatClient("""{"diagnosticSuggestions":[{"diagnostic":"D1","suggestion":"修改接口名稱"}],"findings":[]}""");
        var advisor = new OllamaReviewAdvisor(chat, new OllamaOptions { ChatModel = "qwen-test" }, NullLogger<OllamaReviewAdvisor>.Instance);

        var advice = await advisor.AdviseAsync(Request, CancellationToken.None);

        Assert.Equal("修改介面名稱", advice.DiagnosticSuggestions[0].Suggestion);

        var prompt = chat.LastMessages!.Last().Text;
        Assert.Contains("   1 | public class A", prompt);
        Assert.Contains("D1: line 1, RL1002", prompt);
        Assert.Contains("[E1] Naming > Rules", prompt);
        Assert.Contains("additional findings are disabled", prompt);
        Assert.DoesNotContain("\"summary\"", OllamaReviewAdvisor.SystemPrompt);
        Assert.DoesNotContain(new string('x', OllamaReviewAdvisor.MaxEvidenceLength + 1), prompt); // 片段會截斷
        Assert.Equal("qwen-test", chat.LastOptions!.ModelId);
        Assert.IsType<ChatResponseFormatJson>(chat.LastOptions.ResponseFormat);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AdviseAsync_SendsThinkSetting(bool think)
    {
        var chat = new FakeChatClient("""{"diagnosticSuggestions":[{"diagnostic":"D1","suggestion":"改名"}],"findings":[]}""");
        var advisor = new OllamaReviewAdvisor(chat, new OllamaOptions { ChatThink = think }, NullLogger<OllamaReviewAdvisor>.Instance);

        await advisor.AdviseAsync(Request, CancellationToken.None);

        var request = Assert.IsType<OllamaSharp.Models.Chat.ChatRequest>(chat.LastOptions!.RawRepresentationFactory!(chat));
        Assert.Equal(think, (bool?)request.Think);
    }

    [Fact]
    public async Task AdviseAsync_WithoutThinkSetting_DoesNotSendIt()
    {
        var chat = new FakeChatClient("""{"diagnosticSuggestions":[{"diagnostic":"D1","suggestion":"改名"}],"findings":[]}""");
        var advisor = new OllamaReviewAdvisor(chat, new OllamaOptions { ChatThink = null }, NullLogger<OllamaReviewAdvisor>.Instance);

        await advisor.AdviseAsync(Request, CancellationToken.None);

        Assert.Null(chat.LastOptions!.RawRepresentationFactory);
    }

    [Fact]
    public void DefaultOptions_UseQwen35WithoutThinking()
    {
        var options = new OllamaOptions();

        Assert.Equal("qwen3.5:9b", options.ChatModel);
        Assert.False(options.ChatThink);
    }

    private sealed class FakeChatClient(string reply) : IChatClient
    {
        public IReadOnlyList<ChatMessage>? LastMessages { get; private set; }

        public ChatOptions? LastOptions { get; private set; }

        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
        {
            LastMessages = messages.ToList();
            LastOptions = options;
            return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, reply)));
        }

        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public void Dispose()
        {
        }
    }
}
