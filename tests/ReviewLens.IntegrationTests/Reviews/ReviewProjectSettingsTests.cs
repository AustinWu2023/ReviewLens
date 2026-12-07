using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ReviewLens.Api.Reviews;
using ReviewLens.IntegrationTests.TestSupport;

namespace ReviewLens.IntegrationTests.Reviews;

/// <summary>選用的 projectFile（.csproj）與 editorConfig（.editorconfig）：單檔與多檔 Review 都套用。</summary>
public sealed class ReviewProjectSettingsTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private readonly HttpClient _client = factory.CreateClient();

    private const string MinimalApi = "var builder = WebApplication.CreateBuilder(args);\nvar app = builder.Build();\napp.MapGet(\"/\", () => \"ok\");\napp.Run();";

    private const string Loader = "public sealed class Loader\n{\n    public async Task LoadAsync() => await Task.Delay(1);\n\n    public int Length(string? name) => name.Length;\n}";

    [Fact]
    public async Task WebSdkProjectFile_ResolvesAspNetCoreImplicitUsings()
    {
        var without = await _client.PostAsJsonAsync("/api/reviews", new { fileName = "Program.cs", code = MinimalApi });
        var with = await _client.PostAsJsonAsync("/api/reviews", new
        {
            fileName = "Program.cs",
            code = MinimalApi,
            projectFile = """<Project Sdk="Microsoft.NET.Sdk.Web"><PropertyGroup><ImplicitUsings>enable</ImplicitUsings></PropertyGroup></Project>""",
        });

        Assert.Equal(HttpStatusCode.Created, with.StatusCode);
        Assert.Contains("缺少參考", await SummaryOf(without));
        var summary = await SummaryOf(with);
        Assert.DoesNotContain("缺少參考", summary);
        Assert.Contains("已套用專案設定（.csproj：Microsoft.NET.Sdk.Web、ImplicitUsings enable）。", summary);
    }

    [Fact]
    public async Task Batch_AppliesNullableAndEditorConfigToAllFiles()
    {
        var response = await _client.PostAsJsonAsync("/api/reviews/batch", new
        {
            files = new[] { new { fileName = "Loader.cs", code = Loader }, new { fileName = "Other.cs", code = Loader.Replace("Loader", "Other") } },
            projectFile = "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><Nullable>enable</Nullable></PropertyGroup></Project>",
            editorConfig = "root = true\n\n[*.cs]\ndotnet_diagnostic.CA2007.severity = none\n",
        });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        foreach (var review in json.GetProperty("reviews").EnumerateArray())
        {
            var ids = review.GetProperty("findings").EnumerateArray().Select(f => f.GetProperty("diagnosticId").GetString()).ToList();
            Assert.Contains("CS8602", ids);
            Assert.DoesNotContain("CA2007", ids);
            Assert.Contains("已套用專案設定（.csproj：Nullable enable；.editorconfig）。", review.GetProperty("summary").GetString());
        }
    }

    public static TheoryData<string, string, string> InvalidSettings() => new()
    {
        { "/api/reviews", """{"fileName":"A.cs","code":"class A {}","projectFile":"<Project>"}""", "不是有效的 XML" },
        { "/api/reviews", """{"fileName":"A.cs","code":"class A {}","projectFile":"<Project><PropertyGroup><Nullable>on</Nullable></PropertyGroup></Project>"}""", "Nullable 只能是" },
        { "/api/reviews", """{"fileName":"A.cs","code":"class A {}","projectFile":"<!DOCTYPE Project [<!ENTITY x SYSTEM \"file:///etc/passwd\">]><Project>&x;</Project>"}""", "不是有效的 XML" },
        { "/api/reviews/batch", """{"files":[{"fileName":"A.cs","code":"class A {}"}],"projectFile":"<Package />"}""", "根元素為 Project" },
    };

    [Theory]
    [MemberData(nameof(InvalidSettings))]
    public async Task InvalidProjectFile_Returns400WithReason(string url, string body, string reason)
    {
        var response = await _client.PostAsync(url, new StringContent(body, System.Text.Encoding.UTF8, "application/json"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        var error = Assert.Single(json.GetProperty("errors").EnumerateArray());
        Assert.Equal("projectFile", error.GetProperty("name").GetString());
        Assert.Contains(reason, error.GetProperty("reason").GetString());
    }

    [Fact]
    public async Task SettingsOverLengthLimit_Return400()
    {
        var tooLong = new string('#', ReviewInputRules.MaxSettingsLength + 1);

        var response = await _client.PostAsJsonAsync("/api/reviews", new { fileName = "A.cs", code = "class A {}", editorConfig = tooLong, projectFile = tooLong });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(
            ["editorConfig", "projectFile"],
            json.GetProperty("errors").EnumerateArray().Select(e => e.GetProperty("name").GetString()).Order().ToList());
    }

    private static async Task<string?> SummaryOf(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("summary").GetString();
}
