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
    public void KnowledgeChunk_CannotBeCreatedOutsideTheAggregate()
    {
        var constructors = typeof(KnowledgeChunk).GetConstructors();

        Assert.Empty(constructors); // 只有 internal 建構子，必須透過 KnowledgeDocument.AddChunk 建立
    }
}
