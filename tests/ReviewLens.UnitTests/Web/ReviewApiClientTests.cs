using System.Net;
using System.Text;
using ReviewLens.Web.Reviews;

namespace ReviewLens.UnitTests.Web;

public sealed class ReviewApiClientTests
{
    private static readonly ReviewBatchRequest Request = new([new ReviewFileRequest("A.cs", "class A { }")], "net10.0");

    [Fact]
    public async Task ReviewAsync_ParsesApiJson_WithStringEnums()
    {
        const string json = """
            {
              "summary": "共 1 個檔案，1 項問題（Error 0、Warning 1、Info 0），1 個檔案有問題。",
              "reviews": [{
                "reviewId": "358c8479-3e0a-4ffd-b1cb-901d5e6f6938",
                "fileName": "A.cs",
                "targetFramework": "net10.0",
                "status": "Completed",
                "summary": "Roslyn 分析完成",
                "modelName": null,
                "createdAt": "2026-12-09T01:00:00+00:00",
                "completedAt": "2026-12-09T01:00:01+00:00",
                "findings": [{
                  "startLine": 1, "endLine": 1, "severity": "Warning", "category": "Naming",
                  "message": "msg", "suggestion": "fix", "diagnosticId": "RL1002", "source": "RoslynConfirmed",
                  "references": [{ "title": "t", "url": "https://learn.microsoft.com/x", "chunkId": null }]
                }]
              }]
            }
            """;
        var client = CreateClient(HttpStatusCode.OK, json);

        var result = await client.ReviewAsync(Request, CancellationToken.None);

        Assert.True(result.Succeeded);
        var finding = Assert.Single(Assert.Single(result.Value!.Reviews).Findings);
        Assert.Equal(FindingSeverity.Warning, finding.Severity);
        Assert.Equal(FindingSource.RoslynConfirmed, finding.Source);
    }

    [Fact]
    public async Task ReviewAsync_BadRequest_ReturnsProblemDetailsReasons()
    {
        const string json = """
            { "status": 400, "title": "Bad Request", "errors": [{ "name": "files[0].fileName", "reason": "檔案名稱不可包含路徑。" }] }
            """;
        var client = CreateClient(HttpStatusCode.BadRequest, json);

        var result = await client.ReviewAsync(Request, CancellationToken.None);

        Assert.False(result.Succeeded);
        Assert.Equal("files[0].fileName：檔案名稱不可包含路徑。", Assert.Single(result.Errors));
    }

    [Fact]
    public async Task ReviewAsync_ServerError_ReturnsStatusMessage()
    {
        var client = CreateClient(HttpStatusCode.InternalServerError, "oops");

        var result = await client.ReviewAsync(Request, CancellationToken.None);

        Assert.Contains("500", Assert.Single(result.Errors));
    }

    [Fact]
    public async Task ReviewAsync_ApiUnreachable_ReturnsConnectionMessage()
    {
        var client = new ReviewApiClient(new HttpClient(new StubHandler(_ => throw new HttpRequestException("refused")))
        {
            BaseAddress = new Uri("http://localhost:5080"),
        });

        var result = await client.ReviewAsync(Request, CancellationToken.None);

        Assert.Contains("無法連線", Assert.Single(result.Errors));
    }

    [Fact]
    public async Task GetHealthAsync_Unhealthy503_StillParsesBody()
    {
        const string json = """
            { "status": "Unhealthy", "version": "1.0", "timestamp": "2026-12-09T01:00:00+00:00",
              "dependencies": { "PostgreSQL": { "status": "Unhealthy", "description": "連不上" }, "Ollama": { "status": "Healthy" } } }
            """;
        var client = CreateClient(HttpStatusCode.ServiceUnavailable, json);

        var health = await client.GetHealthAsync(CancellationToken.None);

        Assert.Equal("Unhealthy", health?.Status);
        Assert.Equal("連不上", health?.Dependencies["PostgreSQL"].Description);
    }

    private static ReviewApiClient CreateClient(HttpStatusCode status, string body) =>
        new(new HttpClient(new StubHandler(_ => new HttpResponseMessage(status)
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json"),
        }))
        {
            BaseAddress = new Uri("http://localhost:5080"),
        });

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(respond(request));
    }
}
