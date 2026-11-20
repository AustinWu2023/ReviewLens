using System.Reflection;

namespace ReviewLens.IntegrationTests;

/// <summary>依賴方向規則（計畫書 4.1）：API 只透過 Application 的 DTO 溝通，不直接使用 Domain。</summary>
public sealed class ArchitectureTests
{
    private static readonly Assembly ApiAssembly = typeof(Program).Assembly;

    [Fact]
    public void Api_DoesNotReferenceDomainAssembly()
    {
        var referenced = ApiAssembly.GetReferencedAssemblies().Select(a => a.Name);

        Assert.DoesNotContain("ReviewLens.Domain", referenced);
    }

    [Fact]
    public void ApiRequestAndResponseTypes_AreRecords()
    {
        var dtoTypes = ApiAssembly.GetTypes()
            .Where(t => t.Namespace?.StartsWith("ReviewLens.Api.Features", StringComparison.Ordinal) == true)
            .Where(t => t.IsClass && (t.Name.EndsWith("Request", StringComparison.Ordinal) ||
                                      t.Name.EndsWith("Response", StringComparison.Ordinal) ||
                                      t.Name.EndsWith("Result", StringComparison.Ordinal)))
            .ToList();

        Assert.NotEmpty(dtoTypes);
        var notRecords = dtoTypes.Where(t => t.GetMethod("<Clone>$") is null).Select(t => t.Name).ToList();
        Assert.True(notRecords.Count == 0, $"以下 DTO 不是 record：{string.Join(", ", notRecords)}");
    }
}
