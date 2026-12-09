using ReviewLens.Domain.Common;
using ReviewLens.Domain.Knowledge;

namespace ReviewLens.UnitTests.Domain;

public sealed class KnowledgeDocumentTests
{
    private static KnowledgeDocument NewDocument(string url = "https://learn.microsoft.com/dotnet/x") =>
        KnowledgeDocument.Create("Naming", url, ContentHash.Compute("content"), DateTimeOffset.UnixEpoch);

    [Fact]
    public void AddChunk_AssignsSequentialIndexAndOwner()
    {
        var document = NewDocument();

        var first = document.AddChunk("A", "alpha");
        var second = document.AddChunk(null, "beta");

        Assert.Equal([0, 1], document.Chunks.Select(c => c.ChunkIndex));
        Assert.All(document.Chunks, c => Assert.Equal(document.Id, c.DocumentId));
        Assert.NotEqual(first.Id, second.Id);
    }

    [Fact]
    public void AddChunk_WithEmptyContent_Throws() =>
        Assert.Throws<ArgumentException>(() => NewDocument().AddChunk("A", " "));

    [Theory]
    [InlineData("not a url")]
    [InlineData("ftp://example.com/doc")]
    [InlineData("/relative/path")]
    public void Create_WithInvalidSourceUrl_Throws(string url) =>
        Assert.Throws<DomainException>(() => NewDocument(url));

    [Fact]
    public void SourceKey_UsesSourcePath_WhenProvided_AndIgnoresRevision()
    {
        var v1 = KnowledgeDocument.Create("A", "https://learn.microsoft.com/a", ContentHash.Compute("1"), DateTimeOffset.UnixEpoch, " docs/a.md ", "rev-1");
        var v2 = KnowledgeDocument.Create("A", "https://learn.microsoft.com/a-renamed", ContentHash.Compute("2"), DateTimeOffset.UnixEpoch, "docs/a.md", "rev-2");

        Assert.Equal("docs/a.md", v1.SourcePath);
        Assert.Equal(v1.SourceKey, v2.SourceKey);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public void SourceKey_FallsBackToSourceUrl_WithoutSourcePath(string? sourcePath)
    {
        var document = KnowledgeDocument.Create("A", "https://learn.microsoft.com/a", ContentHash.Compute("1"), DateTimeOffset.UnixEpoch, sourcePath);

        Assert.Null(document.SourcePath);
        Assert.Equal("https://learn.microsoft.com/a", document.SourceKey);
    }

    [Fact]
    public void KnowledgeChunk_CannotBeCreatedOutsideTheAggregate()
    {
        var constructors = typeof(KnowledgeChunk).GetConstructors();

        Assert.Empty(constructors); // 只有 internal 建構子，必須透過 KnowledgeDocument.AddChunk 建立
    }
}
