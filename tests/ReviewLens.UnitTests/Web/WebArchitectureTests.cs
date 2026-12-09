using System.Reflection;
using ReviewLens.Web.Reviews;

namespace ReviewLens.UnitTests.Web;

/// <summary>
/// ReviewLens.Web 的架構規則：網頁只透過 HTTP 呼叫 API，不引用任何 ReviewLens 專案；
/// 第一層命名空間與其他層相同，是功能領域（Reviews、Health）或共用（Common）。
/// </summary>
public sealed class WebArchitectureTests
{
    private static readonly Assembly WebAssembly = typeof(ReviewApiClient).Assembly;

    private static readonly string[] AllowedTopLevelNamespaces = ["Reviews", "Health", "Common"];

    [Fact]
    public void Web_DoesNotReferenceOtherReviewLensProjects()
    {
        var referenced = WebAssembly.GetReferencedAssemblies()
            .Select(a => a.Name!)
            .Where(name => name.StartsWith("ReviewLens.", StringComparison.Ordinal))
            .ToList();

        Assert.Empty(referenced);
    }

    [Fact]
    public void Web_TopLevelNamespaces_AreBusinessCapabilities()
    {
        const string prefix = "ReviewLens.Web.";
        var unknown = WebAssembly.GetTypes()
            .Where(t => t.Namespace?.StartsWith(prefix, StringComparison.Ordinal) == true && !t.Name.StartsWith('<'))
            .Select(t => t.Namespace![prefix.Length..].Split('.')[0])
            .Distinct()
            .Except(AllowedTopLevelNamespaces)
            .ToList();

        Assert.True(unknown.Count == 0, $"ReviewLens.Web 有未登記的第一層命名空間：{string.Join(", ", unknown)}");
    }

    [Fact]
    public void Web_ContractTypes_AreRecords()
    {
        var dtoTypes = WebAssembly.GetTypes()
            .Where(t => t.IsClass && (t.Name.EndsWith("Request", StringComparison.Ordinal) || t.Name.EndsWith("Response", StringComparison.Ordinal)))
            .ToList();

        Assert.NotEmpty(dtoTypes);
        Assert.All(dtoTypes, t => Assert.NotNull(t.GetMethod("<Clone>$")));
    }
}
