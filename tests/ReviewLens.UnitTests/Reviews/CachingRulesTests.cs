using ReviewLens.Application.Reviews;
using ReviewLens.Infrastructure.Reviews.Analysis;
using FindingSeverity = ReviewLens.Domain.Reviews.FindingSeverity;

namespace ReviewLens.UnitTests.Reviews;

/// <summary>RL5001：記憶體快取的項目只設定滑動期限。</summary>
public sealed class CachingRulesTests
{
    private static readonly RoslynCodeAnalyzer Analyzer = new();

    [Fact]
    public async Task SlidingExpirationWithoutAbsoluteExpiration_IsReported()
    {
        var result = await AnalyzeAsync("""
            using Microsoft.Extensions.Caching.Memory;

            public sealed class ProductCache(IMemoryCache cache)
            {
                public string? Entry(string key) =>
                    cache.GetOrCreate(key, entry =>
                    {
                        entry.SlidingExpiration = TimeSpan.FromMinutes(5);
                        return "value";
                    });

                public void Store(string key, string value)
                {
                    var options = new MemoryCacheEntryOptions().SetSlidingExpiration(TimeSpan.FromMinutes(5));
                    cache.Set(key, value, options);
                }

                public void StoreWithInitializer(string key, string value) =>
                    cache.Set(key, value, new MemoryCacheEntryOptions { SlidingExpiration = TimeSpan.FromMinutes(5) });
            }
            """);

        Assert.Equal([8, 14, 19], Lines(result, "RL5001"));
        Assert.All(result.Diagnostics.Where(d => d.Id == "RL5001"), d =>
        {
            Assert.Equal(FindingSeverity.Warning, d.Severity);
            Assert.Contains("絕對期限", d.Suggestion);
        });
    }

    [Fact]
    public async Task SlidingExpirationWithAbsoluteExpiration_OrDistributedOptions_IsNotReported()
    {
        var result = await AnalyzeAsync("""
            using Microsoft.Extensions.Caching.Distributed;
            using Microsoft.Extensions.Caching.Memory;

            public sealed class ProductCache(IMemoryCache cache, IDistributedCache distributed)
            {
                public string? Entry(string key) =>
                    cache.GetOrCreate(key, entry =>
                    {
                        entry.SlidingExpiration = TimeSpan.FromMinutes(5);
                        entry.AbsoluteExpirationRelativeToNow = TimeSpan.FromHours(1);
                        return "value";
                    });

                public void Store(string key, string value)
                {
                    var options = new MemoryCacheEntryOptions()
                        .SetSlidingExpiration(TimeSpan.FromMinutes(5))
                        .SetAbsoluteExpiration(TimeSpan.FromHours(1));
                    cache.Set(key, value, options);
                }

                public void StoreWithInitializer(string key, string value) =>
                    cache.Set(key, value, new MemoryCacheEntryOptions
                    {
                        SlidingExpiration = TimeSpan.FromMinutes(5),
                        AbsoluteExpiration = DateTimeOffset.UtcNow.AddHours(1),
                    });

                public Task StoreDistributedAsync(string key, string value)
                {
                    var options = new DistributedCacheEntryOptions { SlidingExpiration = TimeSpan.FromMinutes(5) };
                    return distributed.SetStringAsync(key, value, options);
                }
            }
            """);

        Assert.Empty(Lines(result, "RL5001"));
    }

    private static List<int> Lines(CodeAnalysisResult result, string id) =>
        result.Diagnostics.Where(d => d.Id == id).Select(d => d.StartLine).ToList();

    private static Task<CodeAnalysisResult> AnalyzeAsync(string code) =>
        Analyzer.AnalyzeAsync("Sample.cs", code, CancellationToken.None);
}
