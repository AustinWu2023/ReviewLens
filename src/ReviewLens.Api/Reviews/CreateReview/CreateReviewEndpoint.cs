using FastEndpoints;
using FluentValidation.Results;
using ReviewLens.Api.Reviews.GetReview;
using ReviewLens.Application.Reviews.CreateReview;

namespace ReviewLens.Api.Reviews.CreateReview;

public sealed class CreateReviewEndpoint(CreateReviewHandler handler, IConfiguration configuration) : Endpoint<CreateReviewRequest, ReviewResponse>
{
    /// <summary>允許 <c>debug=true</c> 的設定；預設關閉，開發環境在 appsettings.Development.json 開啟。</summary>
    public const string AllowDebugKey = "Reviews:AllowDebug";

    public override void Configure()
    {
        Post("/api/reviews");
        AllowAnonymous();
        Description(b => b.WithTags("Reviews").Produces(201, typeof(string), "text/html").ProducesProblemDetails(400));
        Summary(s =>
        {
            s.Summary = "提交 C# 原始碼，建立 Code Review";
            s.Description = "以 Roslyn 分析單一 C# 檔案並附上官方文件引用；設定 Ollama 時由 LLM 補上改善建議。指定 changedLines 時只回報與這些行重疊的 Finding（例如只審查 Git Diff 的異動）。" +
                "指定 format=html 時回傳 HTML 報告，問題標在對應的程式碼行（程式碼不保存，因此只有建立時能取得）。";
            s.ExampleRequest = new CreateReviewRequest(
                "UserService.cs",
                "public class userService { public async void SaveUser() {} }",
                "net10.0");
            s.Responses[201] = "已建立 Review";
            s.Responses[400] = "輸入驗證失敗";
        });
    }

    public override async Task HandleAsync(CreateReviewRequest req, CancellationToken ct)
    {
        if (req.Debug && !configuration.GetValue<bool>(AllowDebugKey))
        {
            AddError(new ValidationFailure("debug", $"目前的環境不允許 debug（需要設定 {AllowDebugKey}=true）。"));
            ThrowIfAnyErrors();
        }

        var trace = req.Debug ? new ReviewTrace() : null;
        var review = await handler.HandleAsync(
            new CreateReviewCommand(
                req.FileName,
                req.Code,
                req.TargetFramework,
                req.ChangedLines?.Select(r => new Application.Reviews.CreateReview.ChangedLineRange(r.Start, r.End)).ToList()),
            trace,
            ct);

        var response = ReviewResponseMapper.ToResponse(review) with { Debug = trace is null ? null : ReviewResponseMapper.ToDebug(trace) };
        if (req.Format == ReviewFormat.Html)
        {
            await SendHtmlReportAsync(response, req, ct);
            return;
        }

        await Send.CreatedAtAsync<GetReviewEndpoint>(new { id = review.Id }, response, cancellation: ct);
    }

    /// <summary>201 Created 加上 Location（同 JSON），內容為 HTML 報告；以 CSP 禁止 script，避免程式碼或 AI 內容被當成 HTML 執行。</summary>
    private async Task SendHtmlReportAsync(ReviewResponse response, CreateReviewRequest req, CancellationToken ct)
    {
        var headers = HttpContext.Response.Headers;
        headers.Location = $"/api/reviews/{response.ReviewId}";
        headers.ContentSecurityPolicy = ReviewHtmlReport.ContentSecurityPolicy;
        headers.XContentTypeOptions = "nosniff";
        headers["Referrer-Policy"] = "no-referrer";

        await Send.StringAsync(
            ReviewHtmlReport.Render(response, req.Code, req.ChangedLines),
            StatusCodes.Status201Created,
            ReviewHtmlReport.ContentType,
            ct);
    }
}
