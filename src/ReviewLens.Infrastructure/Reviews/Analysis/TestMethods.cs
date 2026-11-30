using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ReviewLens.Infrastructure.Reviews.Analysis;

/// <summary>
/// 由測試框架呼叫的方法（xUnit、NUnit、MSTest 的測試、初始化與清除方法）。名稱依單元測試最佳做法（受測方法_情境_預期行為）命名，
/// 由測試框架呼叫而不是由其他程式碼呼叫，不適用 API 的命名規範（例如大小寫、Async 尾碼）。只看語法上的屬性名稱。
/// </summary>
internal static class TestMethods
{
    private static readonly HashSet<string> Attributes = new(StringComparer.Ordinal)
    {
        "Fact", "Theory", "Test", "TestCase", "TestCaseSource", "TestMethod", "DataTestMethod",
        "SetUp", "TearDown", "OneTimeSetUp", "OneTimeTearDown", "TestInitialize", "TestCleanup", "ClassInitialize", "ClassCleanup",
    };

    public static bool IsTestMethod(MethodDeclarationSyntax method) =>
        method.AttributeLists.SelectMany(l => l.Attributes).Select(a => SimpleName(a.Name))
            .Any(name => Attributes.Contains(name) || (name.EndsWith("Attribute", StringComparison.Ordinal) && Attributes.Contains(name[..^"Attribute".Length])));

    private static string SimpleName(NameSyntax name) => name switch
    {
        QualifiedNameSyntax q => q.Right.Identifier.ValueText,
        AliasQualifiedNameSyntax a => a.Name.Identifier.ValueText,
        SimpleNameSyntax s => s.Identifier.ValueText,
        _ => name.ToString(),
    };
}
