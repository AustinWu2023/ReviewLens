using ReviewLens.Application.Reviews;
using ReviewLens.Infrastructure.Reviews.Analysis;

namespace ReviewLens.UnitTests.Reviews;

/// <summary>以真正的 Roslyn 確認 AI 建議中的程式碼片段；建議內容取自模型實際的輸出。</summary>
public sealed class SuggestionCodeVerifierTests
{
    private static readonly RoslynSuggestionCodeVerifier Verifier = new();

    /// <summary>CA2100 的範例：第 8 行以字串串接 SQL。</summary>
    private const string OrderRepository = """
        using System.Data.Common;

        public sealed class OrderRepository(DbConnection connection)
        {
            public async Task DeleteAsync(string name)
            {
                using DbCommand command = connection.CreateCommand();
                command.CommandText = "DELETE FROM Orders WHERE Name = '" + name + "'";
                await command.ExecuteNonQueryAsync();
            }
        }
        """;

    [Theory]
    [InlineData(
        "使用參數化查詢取代字串串連，例如：`command.CommandText = \"DELETE FROM Orders WHERE Name = @Name\"; command.Parameters.Add(new DbParameter { Value = name });`",
        "DbParameter 是抽象類別，無法以 new 建立")]
    [InlineData(
        "將 SQL 查詢中的字串串接改為使用參數化命令。例如：command.CommandText = \"DELETE FROM Orders WHERE Name = @Name\"; command.Parameters.AddWithValue(\"@Name\", name);",
        "DbParameterCollection 沒有 AddWithValue 方法")]
    [InlineData("```csharp\ncommand.Text = \"DELETE FROM Orders WHERE Name = @Name\";\n```", "DbCommand 沒有 Text 成員")]
    [InlineData("改為 `var stream = new Stream();`", "Stream 是抽象類別，無法以 new 建立")]
    [InlineData("改為 `var d = new IDisposable();`", "IDisposable 是介面，無法以 new 建立")]
    [InlineData("改為 `var m = new Math();`", "Math 是靜態類別，無法以 new 建立")]
    public void ReportsCodeThatCannotCompile(string suggestion, string expected)
    {
        Assert.Equal(expected, Verify(OrderRepository, 8, suggestion));
    }

    [Theory]
    // 正確的寫法。
    [InlineData("例如：`DbParameter parameter = command.CreateParameter(); parameter.ParameterName = \"@Name\"; parameter.Value = name; command.Parameters.Add(parameter);`")]
    [InlineData("改為 `await command.ExecuteNonQueryAsync().ConfigureAwait(false);`")]
    // 型別無法解析（套件沒有參考）：無法確定，不回報。
    [InlineData("例如：`command.Parameters.Add(new SqlParameter(\"@Name\", name));`")]
    // 常見套件的擴充方法。
    [InlineData("改用 Dapper：`await connection.ExecuteAsync(\"DELETE FROM Orders WHERE Name = @Name\", new { name });`")]
    // 只寫出名稱，是在描述目前的程式碼。
    [InlineData("不要直接使用 command.CommandText 串接，改用參數。")]
    [InlineData("請改用 command.Parameters.AddWithValue 或類似方法。")]
    // 區域變數不在這裡的範圍內：無法確定，不回報。
    [InlineData("例如：`cmd.Parameters.AddWithValue(\"@Name\", name);`")]
    // 沒有程式碼。
    [InlineData("改用參數化查詢，避免 SQL 注入。")]
    public void AcceptsValidOrUncertainCode(string suggestion)
    {
        Assert.Null(Verify(OrderRepository, 8, suggestion));
    }

    [Fact]
    public void ExtensionMethodInReferencedAssembly_IsAcceptedWithoutUsing()
    {
        const string code = """
            public sealed class PasswordResetService(IServiceProvider services)
            {
                public object Sender() => services.GetService(typeof(object))!;

                public void Reset()
                {
                    var sender = services.GetService(typeof(object));
                }
            }
            """;

        Assert.Null(Verify(code, 7, "改為 `var sender = services.GetRequiredService<IServiceProvider>();`"));
    }

    [Fact]
    public void FileWithUnresolvedUsing_DoesNotReportMissingMethods()
    {
        var code = "using Company.Data.Extensions;\n" + OrderRepository;

        Assert.Null(Verify(code, 9, "例如：command.Parameters.AddWithValue(\"@Name\", name);"));
        Assert.Equal("DbParameter 是抽象類別，無法以 new 建立", Verify(code, 9, "`command.Parameters.Add(new DbParameter { Value = name });`"));
    }

    [Fact]
    public void DiagnosticOnMethodDeclaration_UsesTheMethodBody()
    {
        Assert.Equal(
            "DbParameterCollection 沒有 AddWithValue 方法",
            Verify(OrderRepository, 5, "例如：command.Parameters.AddWithValue(\"@Name\", name);"));
    }

    [Fact]
    public void Verify_ReturnsOneResultPerSuggestion()
    {
        var results = Verifier.Verify(
            new SourceFile("OrderRepository.cs", OrderRepository),
            settings: null,
            [new SuggestionLocation(8, "改用參數化查詢。"), new SuggestionLocation(8, "`var s = new Stream();`"), new SuggestionLocation(99, "`var s = new Stream();`")]);

        Assert.Equal([null, "Stream 是抽象類別，無法以 new 建立", null], results);
    }

    private static string? Verify(string code, int line, string suggestion) =>
        Verifier.Verify(new SourceFile("Sample.cs", code), settings: null, [new SuggestionLocation(line, suggestion)])[0];
}
