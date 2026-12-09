using System.Text.Json;
using ReviewLens.Application.Reviews;
using ReviewLens.Application.Reviews.CreateReview;
using ReviewLens.Infrastructure.Reviews.Analysis;

namespace ReviewLens.UnitTests.Reviews;

/// <summary>
/// AI 建議驗證器的回歸測試：重放過去完整評估中 AI 實際提出的問題（datasets/review-eval/advice-regression.json），不需要呼叫模型。
/// 乾淨案例上的誤報（reject）必須被捨棄，違規案例上命中預期違規的問題（keep）必須保留；
/// knownFalsePositive 是驗證器目前還擋不住的誤報，只記錄不檢查。
/// 只驗證 AI 說法本身：不提供 Roslyn 診斷與文件片段，因此「與 Roslyn 重複」與引用相關的檢查不在範圍內。
/// </summary>
public sealed class AdviceRegressionTests
{
    private static readonly RoslynCodeAnalyzer Analyzer = new();

    [Fact]
    public async Task RecordedAdvice_IsRejectedOrKeptAsLabeled()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "ReviewEval", "advice-regression.json");
        var dataset = JsonSerializer.Deserialize<RegressionDataset>(await File.ReadAllTextAsync(path), JsonOptions)!;
        Assert.NotEmpty(dataset.Cases);

        var failures = new List<string>();
        var checkedFindings = 0;
        foreach (var regressionCase in dataset.Cases)
        {
            var code = string.Join('\n', regressionCase.Code);
            var analysis = await Analyzer.AnalyzeAsync("Sample.cs", code, CancellationToken.None);
            var request = new ReviewAdviceRequest("Sample.cs", code, [], [], analysis.Declarations);

            foreach (var finding in regressionCase.Findings.Where(f => f.Expect != "knownFalsePositive"))
            {
                var advised = new AdvisedFinding(finding.StartLine, finding.EndLine, "Warning", finding.Category, finding.Message, finding.Suggestion, []);
                var result = ReviewAdviceValidator.Validate(
                    new ReviewAdvice([], [advised]), request, [], new Dictionary<(int, string), double>(), analysis.Declarations);

                var kept = result.Findings.Count == 1;
                if (kept != (finding.Expect == "keep"))
                {
                    var reason = result.RejectionDetails.FirstOrDefault()?.Reason ?? "kept";
                    failures.Add($"{regressionCase.Id} 第 {finding.StartLine}-{finding.EndLine} 行 預期 {finding.Expect}，實際 {reason}：{finding.Message}");
                }

                checkedFindings++;
            }
        }

        Assert.True(failures.Count == 0, $"{failures.Count}/{checkedFindings} 筆與標記不符：\n{string.Join('\n', failures)}");
    }

    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    private sealed record RegressionDataset(IReadOnlyList<RegressionCase> Cases);

    private sealed record RegressionCase(string Id, IReadOnlyList<string> Code, IReadOnlyList<RegressionFinding> Findings);

    private sealed record RegressionFinding(int StartLine, int EndLine, string Category, string Message, string? Suggestion, string Expect);
}
