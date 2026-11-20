using ReviewLens.Infrastructure.Knowledge;

namespace ReviewLens.UnitTests.Knowledge;

public sealed class DocFxMarkdownCleanerTests
{
    [Theory]
    [InlineData(":::code language=\"csharp\" source=\"snippets/a.cs\" id=\"x\":::")]
    [InlineData("  :::code language=\"vb\" source=\"snippets/a.vb\":::")]
    [InlineData(":::image type=\"content\" source=\"media/a.png\" alt-text=\"A\":::")]
    [InlineData(":::zone pivot=\"csharp\"")]
    [InlineData("[!INCLUDE [not-current](includes/not-current.md)]")]
    [InlineData("[!INCLUDE[excluded](../includes/config-options/excluded.md)]")]
    [InlineData("> [!div class=\"checklist\"]")]
    [InlineData("<!-- comment -->")]
    public void RemovesDocFxOnlyLines(string line) =>
        Assert.Equal("Before\nAfter\n", DocFxMarkdownCleaner.Clean($"Before\n{line}\nAfter"));

    [Fact]
    public void ConvertsAlertBlocks_AndStripsBlockquotePrefix()
    {
        var cleaned = DocFxMarkdownCleaner.Clean("> [!NOTE]\n> Use async Task instead.");

        Assert.Equal("Note:\nUse async Task instead.\n", cleaned);
    }

    [Theory]
    [InlineData("Call <xref:System.Threading.Tasks.Task.ConfigureAwait%2A>.", "Call System.Threading.Tasks.Task.ConfigureAwait.")]
    [InlineData("Use <xref:System.String?displayProperty=nameWithType>.", "Use System.String.")]
    [InlineData("See [ConfigureAwait](xref:System.Threading.Tasks.Task.ConfigureAwait*).", "See ConfigureAwait.")]
    [InlineData("Read [the guide](../async.md#tasks) first.", "Read the guide first.")]
    [InlineData("![diagram](media/flow.png)Text", "Text")]
    public void KeepsOnlyReadableText(string input, string expected) =>
        Assert.Equal(expected + "\n", DocFxMarkdownCleaner.Clean(input));

    [Fact]
    public void LeavesCodeFencesUntouched()
    {
        const string markdown = "```csharp\n> [!NOTE]\n:::code source=\"a.cs\":::\nvar x = list[0](y);\n```";

        Assert.Equal(markdown + "\n", DocFxMarkdownCleaner.Clean(markdown));
    }

    [Fact]
    public void KeepsDesignGuidelineMarkers()
    {
        const string line = " ✔️ DO name properties using a noun, noun phrase, or adjective.";

        Assert.Equal(line + "\n", DocFxMarkdownCleaner.Clean(line));
    }
}

public sealed class MarkdownHeadingChunkerTests
{
    [Fact]
    public void Chunk_SkipsLinkOnlySections()
    {
        const string markdown = "# Title\n\n## Rule description\n\nUse ConfigureAwait.\n\n## See also\n\n- [Task](xref:System.Threading.Tasks.Task)\n\n## Related links\n\n- [A](a.md)";

        var chunks = new ReviewLens.Infrastructure.Knowledge.MarkdownHeadingChunker().Chunk(markdown);

        var chunk = Assert.Single(chunks);
        Assert.Equal("Rule description", chunk.Heading);
    }
}
