using ReviewLens.Web.Reviews;

namespace ReviewLens.UnitTests.Web;

public sealed class ReviewLinesTests
{
    private static FindingResponse Finding(int start, int end, FindingSeverity severity = FindingSeverity.Warning) =>
        new(start, end, severity, "Naming", "message", null, "RL1002", FindingSource.RoslynConfirmed, []);

    [Fact]
    public void Build_SplitsOnNewLine_AndTrimsCarriageReturn()
    {
        var lines = ReviewLines.Build("a\r\nb\nc", []);

        Assert.Equal(["a", "b", "c"], lines.Select(l => l.Text));
        Assert.Equal([1, 2, 3], lines.Select(l => l.Number));
    }

    [Fact]
    public void Build_HighlightsRange_AndAnnotatesLastLine()
    {
        var finding = Finding(2, 3);

        var lines = ReviewLines.Build("a\nb\nc\nd", [finding]);

        Assert.Equal([null, FindingSeverity.Warning, FindingSeverity.Warning, null], lines.Select(l => l.Severity));
        Assert.Same(finding, Assert.Single(lines[2].Annotations));
        Assert.Empty(lines[1].Annotations);
    }

    [Fact]
    public void Build_OverlappingFindings_UseMostSevere()
    {
        var lines = ReviewLines.Build("a\nb", [Finding(1, 2, FindingSeverity.Info), Finding(2, 2, FindingSeverity.Error)]);

        Assert.Equal(FindingSeverity.Info, lines[0].Severity);
        Assert.Equal(FindingSeverity.Error, lines[1].Severity);
        Assert.Equal([FindingSeverity.Error, FindingSeverity.Info], lines[1].Annotations.Select(f => f.Severity));
    }

    [Fact]
    public void Build_LineOutsideCode_IsShownOnLastLine()
    {
        var finding = Finding(10, 12);

        var lines = ReviewLines.Build("a\nb", [finding]);

        Assert.Same(finding, Assert.Single(lines[1].Annotations));
    }

    [Theory]
    [InlineData("https://learn.microsoft.com/dotnet/csharp", true)]
    [InlineData("http://example.com", true)]
    [InlineData("javascript:alert(1)", false)]
    [InlineData("data:text/html,<script>alert(1)</script>", false)]
    [InlineData("/relative/path", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void IsSafeLink_OnlyAllowsAbsoluteHttp(string? url, bool expected)
    {
        Assert.Equal(expected, ReviewLines.IsSafeLink(url));
    }
}
