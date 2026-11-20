using System.Reflection;
using ReviewLens.Application;
using ReviewLens.Domain.Reviews;

namespace ReviewLens.IntegrationTests.Architecture;

/// <summary>
/// 架構規則：
/// 1. Clean Architecture 依賴方向（計畫書 4.1）：Domain ← Application ← Infrastructure / Api，Api 不直接使用 Domain。
/// 2. Screaming Architecture：各層的第一層資料夾 / 命名空間是功能領域，不是技術分類。
/// </summary>
public sealed class ArchitectureTests
{
    private static readonly Assembly DomainAssembly = typeof(CodeReview).Assembly;
    private static readonly Assembly ApplicationAssembly = typeof(DependencyInjection).Assembly;
    private static readonly Assembly InfrastructureAssembly = typeof(ReviewLens.Infrastructure.DependencyInjection).Assembly;
    private static readonly Assembly ApiAssembly = typeof(Program).Assembly;

    /// <summary>功能領域與允許的共用分類。新增功能時把名稱加進來。</summary>
    private static readonly string[] AllowedTopLevelNamespaces = ["Reviews", "Knowledge", "Health", "Database", "Ollama", "Common"];

    /// <summary>不應作為第一層分類的技術性名稱。</summary>
    private static readonly string[] TechnicalFolderNames =
        ["Features", "Abstractions", "Interfaces", "Services", "Repositories", "Models", "Dtos", "Entities", "InMemory", "Persistence", "Helpers"];

    [Fact]
    public void Domain_DoesNotDependOnOtherLayers()
    {
        Assert.Empty(ReferencedProjectAssemblies(DomainAssembly));
    }

    [Fact]
    public void Application_DependsOnlyOnDomain_AndNoFrameworks()
    {
        var referenced = ApplicationAssembly.GetReferencedAssemblies().Select(a => a.Name!).ToList();

        Assert.Equal(["ReviewLens.Domain"], ReferencedProjectAssemblies(ApplicationAssembly));
        Assert.DoesNotContain(referenced, name =>
            name.StartsWith("FastEndpoints", StringComparison.Ordinal) ||
            name.StartsWith("Npgsql", StringComparison.Ordinal) ||
            name.StartsWith("Microsoft.AspNetCore", StringComparison.Ordinal) ||
            name.StartsWith("Microsoft.EntityFrameworkCore", StringComparison.Ordinal));
    }

    [Fact]
    public void Infrastructure_DoesNotDependOnApi()
    {
        Assert.DoesNotContain("ReviewLens.Api", ReferencedProjectAssemblies(InfrastructureAssembly));
    }

    [Fact]
    public void Api_DoesNotReferenceDomainAssembly()
    {
        Assert.DoesNotContain("ReviewLens.Domain", ReferencedProjectAssemblies(ApiAssembly));
    }

    [Fact]
    public void ApiRequestAndResponseTypes_AreRecords()
    {
        var dtoTypes = ApiAssembly.GetTypes()
            .Where(t => t.Namespace?.StartsWith("ReviewLens.Api.", StringComparison.Ordinal) == true)
            .Where(t => t.IsClass && (t.Name.EndsWith("Request", StringComparison.Ordinal) ||
                                      t.Name.EndsWith("Response", StringComparison.Ordinal) ||
                                      t.Name.EndsWith("Result", StringComparison.Ordinal)))
            .ToList();

        Assert.NotEmpty(dtoTypes);
        var notRecords = dtoTypes.Where(t => t.GetMethod("<Clone>$") is null).Select(t => t.FullName).ToList();
        Assert.True(notRecords.Count == 0, $"以下 DTO 不是 record：{string.Join(", ", notRecords)}");
    }

    [Theory]
    [InlineData("ReviewLens.Domain")]
    [InlineData("ReviewLens.Application")]
    [InlineData("ReviewLens.Infrastructure")]
    [InlineData("ReviewLens.Api")]
    public void TopLevelNamespaces_AreBusinessCapabilities(string assemblyName)
    {
        var assembly = new[] { DomainAssembly, ApplicationAssembly, InfrastructureAssembly, ApiAssembly }
            .Single(a => a.GetName().Name == assemblyName);

        var topLevel = assembly.GetTypes()
            .Where(t => t.Namespace?.StartsWith(assemblyName + ".", StringComparison.Ordinal) == true)
            .Where(t => !t.Name.StartsWith('<'))
            .Select(t => t.Namespace![(assemblyName.Length + 1)..].Split('.')[0])
            .Distinct()
            .ToList();

        var technical = topLevel.Intersect(TechnicalFolderNames).ToList();
        Assert.True(technical.Count == 0, $"{assemblyName} 使用了技術性的第一層命名空間：{string.Join(", ", technical)}");

        var unknown = topLevel.Except(AllowedTopLevelNamespaces).ToList();
        Assert.True(unknown.Count == 0, $"{assemblyName} 有未登記的第一層命名空間：{string.Join(", ", unknown)}（新增功能領域請加入 AllowedTopLevelNamespaces）");
    }

    [Fact]
    public void ApplicationHandlers_LiveInTheirOwnUseCaseNamespace()
    {
        var misplaced = ApplicationAssembly.GetTypes()
            .Where(t => t.Name.EndsWith("Handler", StringComparison.Ordinal))
            .Where(t => t.Namespace?.EndsWith("." + t.Name[..^"Handler".Length], StringComparison.Ordinal) != true)
            .Select(t => t.FullName)
            .ToList();

        Assert.True(misplaced.Count == 0, $"Handler 應放在同名的 use case 命名空間：{string.Join(", ", misplaced)}");
    }

    private static List<string> ReferencedProjectAssemblies(Assembly assembly) =>
        assembly.GetReferencedAssemblies()
            .Select(a => a.Name!)
            .Where(name => name.StartsWith("ReviewLens.", StringComparison.Ordinal))
            .Order()
            .ToList();
}
