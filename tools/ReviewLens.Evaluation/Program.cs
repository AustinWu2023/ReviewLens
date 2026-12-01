using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.AI.Evaluation;
using Microsoft.Extensions.AI.Evaluation.Quality;
using OllamaSharp;
using OllamaSharp.Models.Chat;

var options = EvaluationOptions.Parse(args);
var root = FindRepositoryRoot();
var questions = await Dataset.LoadQuestionsAsync(Path.Combine(root, "datasets/retrieval-eval/questions.json"));
var judgments = await Dataset.LoadJudgmentsAsync(Path.Combine(root, "datasets/retrieval-eval/qrels.json"));
var urlToPath = await Dataset.LoadSourcePathsAsync(Path.Combine(root, "datasets/microsoft-docs/sources.json"));

using var client = new HttpClient { BaseAddress = new Uri(options.ApiUrl), Timeout = TimeSpan.FromSeconds(30) };
var results = new List<QuestionResult>();
var judgeResults = new List<JudgeResult>();
OllamaApiClient? judgeClient = null;
IChatClient? judgeChat = null;
if (options.JudgeUrl is not null)
{
    judgeClient = new OllamaApiClient(new HttpClient { BaseAddress = new Uri(options.JudgeUrl), Timeout = TimeSpan.FromSeconds(120) })
    {
        SelectedModel = options.JudgeModel!,
    };
    judgeChat = ((IChatClient)judgeClient).AsBuilder().ConfigureOptions(chat =>
    {
        chat.MaxOutputTokens = 120;
        chat.RawRepresentationFactory = _ => new ChatRequest { Think = false };
    }).Build();
}
foreach (var question in questions)
{
    var response = await client.GetFromJsonAsync<SearchResponse>($"api/knowledge/search?query={Uri.EscapeDataString(question.Query)}&topK={options.TopK}{(options.Mode is null ? string.Empty : $"&mode={options.Mode}")}")
        ?? throw new InvalidOperationException($"{question.Id}：搜尋 API 沒有回應。");
    var graded = judgments.TryGetValue(question.Id, out var value) ? value : question.Expected.Select(path => new Judgment(path, null, 3)).ToList();
    results.Add(RankingMetrics.Score(question, response.Results, graded, urlToPath, options.TopK));
    if (judgeClient is not null)
    {
        judgeResults.Add(await LocalRetrievalJudge.EvaluateAsync(judgeChat!, options.JudgeModel!, question, response.Results));
    }
}

var report = RankingMetrics.Summarize(results, options);
var output = options.OutputPath ?? Path.Combine(root, "artifacts", "evaluation", $"retrieval-{DateTimeOffset.UtcNow:yyyyMMdd-HHmmss}.json");
Directory.CreateDirectory(Path.GetDirectoryName(output)!);
var metadata = new { judgeModel = options.JudgeModel, judgeUrl = options.JudgeUrl, evaluatorPackage = "Microsoft.Extensions.AI.Evaluation.Quality", evaluatorVersion = "10.11.1" };
await File.WriteAllTextAsync(output, JsonSerializer.Serialize(new { metadata, options, report, results, judgeResults }, Serialization.Options));
Console.WriteLine(Markdown.Report(report, options));
if (judgeResults.Count > 0)
{
    var scored = judgeResults.Where(x => x.Score is not null).Select(x => x.Score!.Value).ToList();
    Console.WriteLine($"| LLM Retrieval judge | {scored.Count} / {judgeResults.Count} 題可解析；平均 {(scored.Count == 0 ? "-" : scored.Average().ToString("F2"))} / 5.00 |");
}
Console.WriteLine($"原始結果：{output}");

static string FindRepositoryRoot()
{
    for (var path = new DirectoryInfo(Environment.CurrentDirectory); path is not null; path = path.Parent)
        if (File.Exists(Path.Combine(path.FullName, "ReviewLens.sln"))) return path.FullName;
    throw new InvalidOperationException("找不到 ReviewLens.sln。");
}

public sealed record EvaluationOptions(string ApiUrl, int TopK, string? Mode, string? OutputPath, string? JudgeUrl, string? JudgeModel)
{
    public static EvaluationOptions Parse(string[] args)
    {
        var api = "http://localhost:5080/"; var topK = 5; string? mode = null; string? output = null; string? judgeUrl = null; string? judgeModel = null;
        for (var i = 0; i < args.Length; i++)
        {
            var option = args[i];
            var value = i + 1 < args.Length ? args[++i] : throw new ArgumentException($"{option} 缺少值。");
            switch (option) { case "--api": api = value; break; case "--top-k": topK = int.Parse(value); break; case "--mode": mode = value; break; case "--output": output = value; break; case "--judge-url": judgeUrl = value; break; case "--judge-model": judgeModel = value; break; default: throw new ArgumentException($"不支援的選項：{option}"); }
        }
        if (topK < 1) throw new ArgumentOutOfRangeException(nameof(topK), "--top-k 必須大於零。");
        if ((judgeUrl is null) != (judgeModel is null)) throw new ArgumentException("--judge-url 與 --judge-model 必須一起指定。");
        return new(api.TrimEnd('/') + "/", topK, mode, output, judgeUrl?.TrimEnd('/') + "/", judgeModel);
    }
}

public sealed record Question(string Id, string Query, List<string> Expected);
public sealed record Judgment(string SourcePath, string? Heading, int Relevance);
public sealed record SearchResponse(List<SearchResult> Results);
public sealed record SearchResult(string SourceUrl, string? Heading, string? Content = null);
public sealed record JudgeResult(string Id, double? Score, string? Reason);
public sealed record LocalJudgeOutput(int Score, string Reason);
public sealed record QuestionResult(string Id, int Rank, double ReciprocalRank, double Ndcg, double Fidelity, int Holes);
public sealed record Summary(int Questions, double HitAt1, double HitAtK, double Mrr, double Ndcg, double Fidelity, double Holes);

public static class Dataset
{
    public static async Task<List<Question>> LoadQuestionsAsync(string path) => (await JsonSerializer.DeserializeAsync<QuestionFile>(File.OpenRead(path), Serialization.Options))?.Questions ?? throw new InvalidOperationException("無法讀取 questions.json。");
    public static async Task<Dictionary<string, List<Judgment>>> LoadJudgmentsAsync(string path) => (await JsonSerializer.DeserializeAsync<JudgmentFile>(File.OpenRead(path), Serialization.Options))?.Questions.ToDictionary(x => x.Id, x => x.Judgments) ?? [];
    public static async Task<Dictionary<string, string>> LoadSourcePathsAsync(string path) => (await JsonSerializer.DeserializeAsync<SourceFile>(File.OpenRead(path), Serialization.Options))?.Documents.ToDictionary(x => x.LearnUrl, x => x.Path) ?? throw new InvalidOperationException("無法讀取 sources.json。");
    private sealed record QuestionFile(List<Question> Questions);
    private sealed record JudgmentFile(List<JudgmentQuestion> Questions);
    private sealed record JudgmentQuestion(string Id, List<Judgment> Judgments);
    private sealed record SourceFile(List<Source> Documents);
    private sealed record Source(string LearnUrl, string Path);
}

public static class Serialization
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web) { WriteIndented = true };
}

public static class RankingMetrics
{
    public static QuestionResult Score(Question question, List<SearchResult> search, List<Judgment> judgments, Dictionary<string, string> urls, int k)
    {
        var expected = judgments.ToDictionary(x => (x.SourcePath, x.Heading ?? string.Empty), x => x.Relevance);
        var ranks = search.Take(k).Select((x, i) => (Path: urls.GetValueOrDefault(x.SourceUrl, x.SourceUrl), Heading: x.Heading ?? string.Empty, Rank: i + 1)).ToList();
        var counted = new HashSet<(string Path, string Heading)>();
        var relevance = ranks.Select(x =>
        {
            var key = expected.ContainsKey((x.Path, x.Heading)) ? (x.Path, x.Heading) : (x.Path, string.Empty);
            return expected.TryGetValue(key, out var score) && counted.Add(key) ? score : 0;
        }).ToList();
        var rank = relevance.FindIndex(x => x > 0) + 1;
        var dcg = relevance.Select((r, i) => (Math.Pow(2, r) - 1) / Math.Log2(i + 2)).Sum();
        var ideal = expected.Values.OrderDescending().Take(k).Select((r, i) => (Math.Pow(2, r) - 1) / Math.Log2(i + 2)).Sum();
        var found = relevance.Count(x => x > 0); var wanted = expected.Count;
        return new(question.Id, rank, rank == 0 ? 0 : 1d / rank, ideal == 0 ? 0 : dcg / ideal, wanted == 0 ? 0 : (double)found / wanted, Math.Max(0, wanted - found));
    }
    public static Summary Summarize(List<QuestionResult> r, EvaluationOptions o) => new(r.Count, r.Average(x => x.Rank == 1 ? 1 : 0), r.Average(x => x.Rank > 0 ? 1 : 0), r.Average(x => x.ReciprocalRank), r.Average(x => x.Ndcg), r.Average(x => x.Fidelity), r.Average(x => x.Holes));
}

public static class Markdown
{
    public static string Report(Summary s, EvaluationOptions o) => $"## 檢索排序評估：{o.Mode ?? "預設"}（{s.Questions} 題，Top-{o.TopK}）\n\n| 指標 | 結果 |\n| --- | --- |\n| Hit@1 | {s.HitAt1:P1} |\n| Hit@{o.TopK} | {s.HitAtK:P1} |\n| MRR@{o.TopK} | {s.Mrr:F3} |\n| NDCG@{o.TopK} | {s.Ndcg:F3} |\n| Fidelity@{o.TopK} | {s.Fidelity:P1} |\n| Holes@{o.TopK} | {s.Holes:F2} |";
}

public static class LocalRetrievalJudge
{
    private const string SystemPrompt = """
        You evaluate retrieval quality for a RAG system. Given one user query and ordered retrieved documentation chunks, score whether the chunks are relevant and ranked well.
        Score 5: the first chunks directly answer the query; 3: useful but incomplete or poorly ranked; 1: irrelevant. Do not use outside knowledge.
        Return JSON only: {"score": <integer 1 to 5>, "reason": "<brief Traditional Chinese reason>"}.
        """;

    private static readonly ChatResponseFormat Format = ChatResponseFormat.ForJsonSchema(JsonDocument.Parse("""
        {"type":"object","additionalProperties":false,"required":["score","reason"],"properties":{"score":{"type":"integer","minimum":1,"maximum":5},"reason":{"type":"string","minLength":1,"maxLength":300}}}
        """).RootElement, "retrieval_judge");

    public static async Task<JudgeResult> EvaluateAsync(IChatClient chat, string model, Question question, List<SearchResult> results)
    {
        var chunks = string.Join("\n\n", results.Select((r, i) => $"[{i + 1}] {r.Heading ?? "Untitled"}\n{r.Content ?? string.Empty}"));
        try
        {
            var response = await chat.GetResponseAsync(
                [new ChatMessage(Microsoft.Extensions.AI.ChatRole.System, SystemPrompt), new ChatMessage(Microsoft.Extensions.AI.ChatRole.User, $"Query:\n{question.Query}\n\nRetrieved chunks:\n{chunks}")],
                new ChatOptions { ModelId = model, Temperature = 0, ResponseFormat = Format, MaxOutputTokens = 120 });
            var output = JsonSerializer.Deserialize<LocalJudgeOutput>(response.Text, Serialization.Options);
            return output is { Score: >= 1 and <= 5 } ? new(question.Id, output.Score, output.Reason) : new(question.Id, null, "無法驗證 judge JSON 分數。");
        }
        catch (Exception ex)
        {
            return new(question.Id, null, ex.Message);
        }
    }
}
