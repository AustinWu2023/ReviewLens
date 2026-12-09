namespace ReviewLens.UnitTests.Evaluation;

public sealed class RankingMetricsTests
{
    private static readonly Dictionary<string, string> Sources = new()
    {
        ["https://example.test/a"] = "a.md",
        ["https://example.test/b"] = "b.md",
    };

    [Fact]
    public void Score_IdealRanking_ReturnsPerfectMetrics()
    {
        var result = RankingMetrics.Score(new Question("q", "query", []),
            [new("https://example.test/a", null), new("https://example.test/b", null)],
            [new("a.md", null, 3), new("b.md", null, 1)], Sources, 2);

        Assert.Equal(1, result.Rank);
        Assert.Equal(1, result.Ndcg);
        Assert.Equal(1, result.Fidelity);
        Assert.Equal(0, result.Holes);
    }

    [Fact]
    public void Score_MissingRelevantDocument_ReportsHole()
    {
        var result = RankingMetrics.Score(new Question("q", "query", []),
            [new("https://example.test/b", null)], [new("a.md", null, 3)], Sources, 1);

        Assert.Equal(0, result.Rank);
        Assert.Equal(0, result.Ndcg);
        Assert.Equal(0, result.Fidelity);
        Assert.Equal(1, result.Holes);
    }

    [Fact]
    public void Score_DuplicateChunksForDocument_CountsDocumentOnce()
    {
        var result = RankingMetrics.Score(new Question("q", "query", []),
            [new("https://example.test/a", "one"), new("https://example.test/a", "two")],
            [new("a.md", null, 3)], Sources, 2);

        Assert.Equal(1, result.Fidelity);
        Assert.Equal(1, result.Ndcg);
    }

    [Fact]
    public void Options_RequiresJudgeUrlAndModelTogether()
    {
        Assert.Throws<ArgumentException>(() => EvaluationOptions.Parse(["--judge-url", "http://localhost:11434"]));
        Assert.Throws<ArgumentException>(() => EvaluationOptions.Parse(["--judge-model", "qwen3.6:35b-a3b"]));
    }
}
