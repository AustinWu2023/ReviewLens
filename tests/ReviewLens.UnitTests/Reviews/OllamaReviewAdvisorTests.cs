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
    [InlineData(2, 2, "File.WriteAllLines(path, lines);")]
    [InlineData(2, 3, "File.WriteAllLines(path, lines); await notifier.NotifyAsync(path);")]
    [InlineData(1, 4, null)]
    [InlineData(5, 5, null)]
    [InlineData(4, 4, null)]
    public void FlaggedCode_IsTheTrimmedDiagnosticLines(int start, int end, string? expected)
    {
        string[] lines = ["public async Task ExportAsync(string path)", "    File.WriteAllLines(path, lines);", "    await notifier.NotifyAsync(path);", "   "];

        Assert.Equal(expected, OllamaReviewAdvisor.FlaggedCode(lines, start, end));
    }

    [Fact]
    public async Task AdviseAsync_SendsFlaggedCodeOfEachDiagnostic()
    {
        var chat = new FakeChatClient("""{"diagnosticSuggestions":[{"diagnostic":"D1","suggestion":"改名"}],"findings":[]}""");
        var advisor = new OllamaReviewAdvisor(chat, new OllamaOptions(), NullLogger<OllamaReviewAdvisor>.Instance);

        await advisor.AdviseAsync(Request, CancellationToken.None);

        var line = Request.Code.ReplaceLineEndings("\n").Split('\n')[Request.Diagnostics[0].Diagnostic.StartLine - 1].Trim();
        Assert.Contains($"    Flagged code: {line}", chat.LastMessages!.Last().Text);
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
    public void DefaultOptions_UseQwen36WithoutThinking_AndSeparateGuidelineCheck()
    {
        var options = new OllamaOptions();

        Assert.Equal("qwen3.6:35b-a3b", options.ChatModel);
        Assert.False(options.ChatThink);
        Assert.True(options.SeparateGuidelineCheck);
        Assert.False(options.AllowAdditionalFindings);
    }

    [Fact]
    public async Task SeparateGuidelineCheck_AsksOneExcerptPerCall_AndSkipsFailedChecks()
    {
        var request = Request with
        {
            Evidence =
            [
                new LabeledEvidence("E1", new KnowledgeSearchHit(Guid.NewGuid(), Guid.NewGuid(), "Members", "Names of Methods", "DO give methods names that are verbs.", "https://x", null, 1)),
                new LabeledEvidence("E2", new KnowledgeSearchHit(Guid.NewGuid(), Guid.NewGuid(), "Members", "Names of Events", "events", "https://y", null, 1)),
            ],
        };
        var chat = new ScriptedChatClient(messages =>
        {
            var user = messages[^1].Text;
            return messages[0].Text == OllamaReviewAdvisor.SystemPrompt
                ? """{"diagnosticSuggestions":[{"diagnostic":"D1","suggestion":"改名"}],"findings":[]}"""
                : user.Contains("[E1]", StringComparison.Ordinal)
                    ? """{"checks":[{"startLine":2,"endLine":2,"identifier":"Name","words":"Name/noun = noun","assessment":"Name is a noun, not a verb.","violates":true,"severity":"Info","message":"方法名稱不是動詞","suggestion":"改為 GetName","quote":"DO give methods names that are verbs."},{"startLine":3,"endLine":3,"identifier":"Save","words":"Save/verb = verb","assessment":"Save is a verb.","violates":false,"severity":"Info","message":"","suggestion":"","quote":""}]}"""
                    : "not json";
        });
        var options = new OllamaOptions { AllowAdditionalFindings = true, SeparateGuidelineCheck = true };
        var advisor = new OllamaReviewAdvisor(chat, options, NullLogger<OllamaReviewAdvisor>.Instance);

        var advice = await advisor.AdviseAsync(request, CancellationToken.None);

        Assert.Equal(3, chat.Calls.Count);
        var main = chat.Calls.Single(c => c.Messages[0].Text == OllamaReviewAdvisor.SystemPrompt);
        Assert.Contains("additional findings are disabled", main.Messages[1].Text);
        Assert.Equal("改名", Assert.Single(advice.DiagnosticSuggestions).Suggestion);

        var finding = Assert.Single(advice.Findings);
        Assert.Equal(["E1"], finding.EvidenceLabels);
        Assert.Equal("Names of Methods", finding.Category);
        Assert.Equal("DO give methods names that are verbs.", finding.Quote);
        Assert.Equal("Name", finding.Identifier);
    }

    [Fact]
    public async Task SeparateGuidelineCheck_WithoutDiagnostics_SkipsSuggestionCall()
    {
        var chat = new ScriptedChatClient(_ => """{"checks":[]}""");
        var advisor = new OllamaReviewAdvisor(chat, new OllamaOptions { AllowAdditionalFindings = true, SeparateGuidelineCheck = true }, NullLogger<OllamaReviewAdvisor>.Instance);

        var advice = await advisor.AdviseAsync(Request with { Diagnostics = [] }, CancellationToken.None);

        Assert.Equal(OllamaReviewAdvisor.GuidelineCheckPrompt, Assert.Single(chat.Calls).Messages[0].Text);
        Assert.Empty(advice.Findings);
    }

    [Fact]
    public async Task SeparateGuidelineCheck_AllChecksFail_ThrowsInsteadOfReportingNoFindings()
    {
        var chat = new ScriptedChatClient(_ => throw new HttpRequestException("connection refused"));
        var advisor = new OllamaReviewAdvisor(chat, new OllamaOptions { AllowAdditionalFindings = true, SeparateGuidelineCheck = true }, NullLogger<OllamaReviewAdvisor>.Instance);

        await Assert.ThrowsAsync<InvalidOperationException>(() => advisor.AdviseAsync(Request with { Diagnostics = [] }, CancellationToken.None));
    }

    [Fact]
    public async Task RequestOverride_EnablesSeparateGuidelineCheck_WhenOptionIsOff()
    {
        var chat = new ScriptedChatClient(_ => """{"checks":[]}""");
        var advisor = new OllamaReviewAdvisor(chat, new OllamaOptions { AllowAdditionalFindings = false, SeparateGuidelineCheck = true }, NullLogger<OllamaReviewAdvisor>.Instance);

        await advisor.AdviseAsync(Request with { Diagnostics = [], AllowAdditionalFindings = true }, CancellationToken.None);

        Assert.NotEmpty(chat.Calls);
        Assert.All(chat.Calls, c => Assert.Equal(OllamaReviewAdvisor.GuidelineCheckPrompt, c.Messages[0].Text));
    }

    [Fact]
    public async Task RequestOverride_DisablesGuidelineCheck_WhenOptionIsOn()
    {
        var chat = new ScriptedChatClient(_ => """{"diagnosticSuggestions":[],"findings":[]}""");
        var advisor = new OllamaReviewAdvisor(chat, new OllamaOptions { AllowAdditionalFindings = true, SeparateGuidelineCheck = true }, NullLogger<OllamaReviewAdvisor>.Instance);

        await advisor.AdviseAsync(Request with { AllowAdditionalFindings = false }, CancellationToken.None);

        var call = Assert.Single(chat.Calls);
        Assert.Equal(OllamaReviewAdvisor.SystemPrompt, call.Messages[0].Text);
        Assert.Contains("additional findings are disabled", call.Messages[1].Text);
    }

    [Fact]
    public void GuidelineCheckPrompt_ListsDeclaredNames_OneLinePerDeclaration()
    {
        var request = Request with
        {
            Declarations =
            [
                new CodeDeclaration("Qty", DeclarationKind.Property, 3, TypeName: "int"),
                new CodeDeclaration("OrderLine", DeclarationKind.Type, 1, TypeName: "Entity"),
                new CodeDeclaration("OrderLine", DeclarationKind.Type, 1, TypeName: "IDisposable"),
                new CodeDeclaration("IConverter", DeclarationKind.Interface, 5),
            ],
        };

        var prompt = OllamaReviewAdvisor.BuildGuidelineCheckPrompt(request, request.Evidence[0]);

        Assert.Contains(
            "Declared names:\n- line 1: type OrderLine : Entity, IDisposable\n- line 3: property Qty (int)\n- line 5: interface IConverter\n",
            prompt.ReplaceLineEndings("\n"));
        Assert.DoesNotContain("Declared names:", OllamaReviewAdvisor.BuildGuidelineCheckPrompt(Request, Request.Evidence[0]));
    }

    [Fact]
    public void GuidelineCheckPrompt_MarksTheFocusAsNotPartOfTheExcerpt()
    {
        var hit = new KnowledgeSearchHit(Guid.NewGuid(), Guid.NewGuid(), "Async", "Wait for multiple tasks to complete", "Use Task.WhenAll.", "https://x", null, 1);
        var request = Request with
        {
            Code = "class L\n{\n    async Task<List<int>> M(int[] ids, Store s)\n    {\n        List<int> r = [];\n        foreach (var id in ids) { r.Add(await s.GetAsync(id)); }\n        return r;\n    }\n}",
            Evidence = [new LabeledEvidence("E1", hit)],
        };

        var prompt = OllamaReviewAdvisor.BuildGuidelineCheckPrompt(request, request.Evidence[0]);

        Assert.Contains("Focus (written by the reviewer, not part of the excerpt; never use it as \"quote\"): This excerpt was selected because", prompt, StringComparison.Ordinal);
    }

    private sealed class ScriptedChatClient(Func<IReadOnlyList<ChatMessage>, string> reply) : IChatClient
    {
        public List<(IReadOnlyList<ChatMessage> Messages, ChatOptions? Options)> Calls { get; } = [];

        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
        {
            var list = messages.ToList();
            lock (Calls)
            {
                Calls.Add((list, options));
            }

            return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, reply(list))));
        }

        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public void Dispose()
        {
        }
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
