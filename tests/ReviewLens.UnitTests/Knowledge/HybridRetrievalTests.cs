using ReviewLens.Application.Knowledge;
using ReviewLens.Domain.Knowledge;
using ReviewLens.Infrastructure.Knowledge;

namespace ReviewLens.UnitTests.Knowledge;

public sealed class HybridRetrievalTests
{
    [Theory]
    [InlineData("ConfigureAwait(false) 應該在什麼時候使用？", "configureawait | false")]
    [InlineData("GC.SuppressFinalize 要怎麼正確呼叫", "gc | suppressfinalize")]
    [InlineData("CA2007 ca2007", "ca2007")]
    [InlineData("dotnet_naming_rule", "dotnet | naming | rule")]
    [InlineData("介面名稱要加 I 前綴嗎", null)]
    [InlineData("'; DROP TABLE x; --", "drop | table")]
    public void KeywordQuery_KeepsEnglishTermsOnly_JoinedWithOr(string query, string? expected) =>
        Assert.Equal(expected, KeywordQuery.ToTsQuery(query));

    [Fact]
    public void Fuse_RanksItemsFoundByBothListsFirst()
    {
        var a = new KnowledgeChunkId(Guid.NewGuid());
        var b = new KnowledgeChunkId(Guid.NewGuid());
        var c = new KnowledgeChunkId(Guid.NewGuid());

        var fused = PostgresKnowledgeRetriever.Fuse(
            [(a, 0.9), (b, 0.8)],
            [(c, 5.0), (b, 4.0)]);

        Assert.Equal([b, a, c], fused.Select(x => x.Id));
        Assert.Equal(1.0 / 62 + 1.0 / 62, fused[0].Score, 10); // b 在兩邊都是第 2 名
        Assert.Equal(1.0 / 61, fused[1].Score, 10);
    }

    [Theory]
    [InlineData(RetrievalStrategy.Vector)]
    [InlineData(RetrievalStrategy.Hybrid)]
    public async Task InMemoryStore_SupportsKeywordOnly(RetrievalStrategy strategy)
    {
        var store = new InMemoryKnowledgeStore();

        await Assert.ThrowsAsync<RetrievalStrategyNotSupportedException>(() =>
            store.SearchAsync("async", 5, strategy, filter: null, CancellationToken.None));
        Assert.Equal(InMemoryKnowledgeStore.Mode, (await store.SearchAsync("async", 5, RetrievalStrategy.Keyword, filter: null, CancellationToken.None)).RetrievalMode);
    }
}
