using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using OllamaSharp;
using OllamaSharp.Models;
using ReviewLens.Application.Knowledge;
using ReviewLens.Application.Reviews;
using ReviewLens.Infrastructure.Ollama;
using OllamaChatRequest = OllamaSharp.Models.Chat.ChatRequest;

namespace ReviewLens.Infrastructure.Reviews.Advice;

/// <summary>
/// 以 Ollama 挑選程式碼可能違反的官方規範（<see cref="IGuidelineSelector"/>）。
/// Prompt 與原型實驗相同（見 docs/review-evaluation.md「由 LLM 挑選規範」）；回答是純文字，解析不到時視為沒有挑選。
/// </summary>
public sealed partial class OllamaGuidelineSelector(IChatClient chatClient, OllamaOptions options, ILogger<OllamaGuidelineSelector> logger)
    : IGuidelineSelector
{
    /// <summary>問題描述的數量上限（每項各檢索一次候選片段）。</summary>
    public const int MaxProblems = 3;

    /// <summary>重新排序時，每個候選片段放進 Prompt 的字元數。</summary>
    public const int MaxCandidateLength = 300;

    /// <summary>章節挑選的數量上限。</summary>
    public const int MaxSections = 3;

    public const string ProblemsPrompt =
        "You are a senior .NET reviewer. Read the C# code and list up to 3 potential problems a reviewer should check against the official .NET guidelines " +
        "(design guidelines, async programming, EF Core performance, dependency injection, threading, caching, security, naming). " +
        "Write each as one short English sentence in the style of a guideline, for example 'Avoid calling Task.Wait; await tasks instead'. " +
        "One per line, no numbering, no other text. If nothing stands out, answer NONE.";

    public const string RerankPrompt =
        "You are a senior .NET reviewer. Given C# code and numbered excerpts from official .NET documentation, pick the excerpts whose guidance the code most likely VIOLATES. " +
        "Answer with up to 2 excerpt numbers, most relevant first, separated by commas (for example: 7, 3). Answer NONE if no excerpt applies. No other text.";

    public const string SectionsPrompt =
        "You are a senior .NET reviewer. Below is a catalog of sections from official .NET documentation. Read the C# code and pick the sections whose guidance the code most likely VIOLATES. " +
        "Answer with up to 3 lines, most relevant first, each in the form 'S<number>: <one short English sentence describing the problem in the code>'. Answer NONE if nothing applies. No other text.";

    public async Task<IReadOnlyList<string>> DescribeProblemsAsync(string code, CancellationToken cancellationToken)
    {
        var answer = await AskAsync(ProblemsPrompt, code, maxOutputTokens: 200, cancellationToken);
        return ParseProblems(answer);
    }

    public async Task<int?> PickExcerptAsync(string code, IReadOnlyList<KnowledgeSearchHit> candidates, CancellationToken cancellationToken)
    {
        var answer = await AskAsync(RerankPrompt, BuildRerankPrompt(code, candidates), maxOutputTokens: 120, cancellationToken);
        return ParseExcerpt(answer, candidates.Count);
    }

    public async Task<IReadOnlyList<SectionPick>> PickSectionsAsync(string code, IReadOnlyList<GuidelineSection> sections, CancellationToken cancellationToken)
    {
        var answer = await AskAsync($"{SectionsPrompt}\n\nCatalog:\n{BuildCatalog(sections)}", $"Code:\n{code}", maxOutputTokens: 200, cancellationToken);
        return ParseSections(answer, sections.Count);
    }

    public static string BuildRerankPrompt(string code, IReadOnlyList<KnowledgeSearchHit> candidates)
    {
        var text = new StringBuilder($"Code:\n{code}\n\nExcerpts:\n");
        for (var i = 0; i < candidates.Count; i++)
        {
            var hit = candidates[i];
            var content = hit.Content.Length <= MaxCandidateLength ? hit.Content : hit.Content[..MaxCandidateLength];
            text.Append(CultureInfo.InvariantCulture, $"\n[{i + 1}] {hit.Title} › {hit.Heading}\n{content}\n");
        }

        return text.ToString();
    }

    public static string BuildCatalog(IReadOnlyList<GuidelineSection> sections) =>
        string.Join('\n', sections.Select((s, i) => $"S{i + 1}: {s.Title} › {s.Heading}"));

    /// <summary>每行一項，去除項目符號與編號；NONE 或空白時回傳空清單。</summary>
    public static IReadOnlyList<string> ParseProblems(string answer) =>
        IsNone(answer)
            ? []
            : answer.Split('\n')
                .Select(line => ListMarker().Replace(line, string.Empty).Trim())
                .Where(line => line.Length > 0)
                .Take(MaxProblems)
                .ToList();

    /// <summary>取第一個編號（從 1 開始）並轉成索引；不在範圍內或 NONE 時回傳 null。</summary>
    public static int? ParseExcerpt(string answer, int count) =>
        !IsNone(answer) && Number().Match(answer) is { Success: true } match &&
        int.TryParse(match.Value, NumberStyles.None, CultureInfo.InvariantCulture, out var number) && number >= 1 && number <= count
            ? number - 1
            : null;

    /// <summary>解析「S12: problem」格式的每一行；編號不在目錄範圍內的略過。</summary>
    public static IReadOnlyList<SectionPick> ParseSections(string answer, int count) =>
        IsNone(answer)
            ? []
            : SectionLine().Matches(answer)
                .Select(m => (Number: int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture), Problem: m.Groups[2].Value.Trim()))
                .Where(p => p.Number >= 1 && p.Number <= count)
                .Select(p => new SectionPick(p.Number - 1, p.Problem))
                .Take(MaxSections)
                .ToList();

    private static bool IsNone(string answer) =>
        string.IsNullOrWhiteSpace(answer) || answer.TrimStart().StartsWith("NONE", StringComparison.OrdinalIgnoreCase);

    private async Task<string> AskAsync(string system, string user, int maxOutputTokens, CancellationToken cancellationToken)
    {
        var chatOptions = new ChatOptions { ModelId = options.ChatModel, Temperature = 0 };
        if (options.ChatThink is { } think)
        {
            chatOptions.RawRepresentationFactory = _ => new OllamaChatRequest { Think = think };
        }

        chatOptions.AddOllamaOption(OllamaOption.NumCtx, options.ChatContextLength);
        chatOptions.AddOllamaOption(OllamaOption.NumPredict, maxOutputTokens);

        var response = await chatClient.GetResponseAsync(
            [new ChatMessage(ChatRole.System, system), new ChatMessage(ChatRole.User, user)], chatOptions, cancellationToken);
        LogAnswer(logger, response.Text);
        return response.Text.Trim();
    }

    [LoggerMessage(Level = LogLevel.Debug, Message = "規範挑選的回應：{Answer}")]
    private static partial void LogAnswer(ILogger logger, string answer);

    [GeneratedRegex(@"^\s*(?:[-•*]|\d+[.)])\s*")]
    private static partial Regex ListMarker();

    [GeneratedRegex(@"\d+")]
    private static partial Regex Number();

    [GeneratedRegex(@"S(\d+)\s*:\s*(.*)")]
    private static partial Regex SectionLine();
}
