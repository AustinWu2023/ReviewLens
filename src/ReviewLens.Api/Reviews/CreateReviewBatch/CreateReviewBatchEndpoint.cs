using FastEndpoints;
using FluentValidation.Results;
using ReviewLens.Api.Reviews.CreateReview;
using ReviewLens.Application.Reviews.CreateReview;

namespace ReviewLens.Api.Reviews.CreateReviewBatch;

public sealed class CreateReviewBatchEndpoint(CreateReviewHandler handler, IConfiguration configuration)
    : Endpoint<CreateReviewBatchRequest, ReviewBatchResponse>
{
    public override void Configure()
    {
        Post("/api/reviews/batch");
        AllowAnonymous();
        Description(b => b.WithTags("Reviews").Produces(200, typeof(string), "text/html").ProducesProblemDetails(400));
        Summary(s =>
        {
            s.Summary = "一次提交多個 C# 檔案，建立 Code Review";
            s.Description = "同一個專案的多個檔案一起以 Roslyn 分析（彼此的型別、partial 類別的其他部分都能解析），每個檔案各建立一筆 Review。" +
                $"最多 {CreateReviewBatchValidator.MaxFiles} 個檔案、總長 {CreateReviewBatchValidator.MaxTotalCodeLength:N0} 字元；" +
                "開啟 AI 時每個檔案約 15 秒，依序處理。指定 format=html 時回傳 HTML 報告。";
            s.ExampleRequest = new CreateReviewBatchRequest(
                [
                    new ReviewFileRequest("UserService.cs", "public class userService(IUserStore store) { public async void SaveUser() {} }"),
                    new ReviewFileRequest("IUserStore.cs", "public interface IUserStore { }"),
                ],
                "net10.0");
            s.Responses[200] = "每個檔案的 Review";
            s.Responses[400] = "輸入驗證失敗";
        });
    }

    public override async Task HandleAsync(CreateReviewBatchRequest req, CancellationToken ct)
    {
        if (req.Debug && !configuration.GetValue<bool>(CreateReviewEndpoint.AllowDebugKey))
        {
            AddError(new ValidationFailure("debug", $"目前的環境不允許 debug（需要設定 {CreateReviewEndpoint.AllowDebugKey}=true）。"));
            ThrowIfAnyErrors();
        }

        var traces = req.Debug ? req.Files.Select(_ => new ReviewTrace()).ToList() : null;
        var reviews = await handler.HandleAsync(
            new CreateReviewBatchCommand(
                req.Files.Select(f => new ReviewFileInput(
                    f.FileName,
                    f.Code,
                    f.ChangedLines?.Select(r => new Application.Reviews.CreateReview.ChangedLineRange(r.Start, r.End)).ToList())).ToList(),
                req.TargetFramework,
                Application.Reviews.ProjectSettings.From(req.ProjectFile, req.EditorConfig),
                req.AdditionalFindings),
            traces,
            ct);

        var responses = reviews
            .Select((review, i) => ReviewResponseMapper.ToResponse(review) with { Debug = traces is null ? null : ReviewResponseMapper.ToDebug(traces[i]) })
            .ToList();
        var batch = new ReviewBatchResponse(Summarize(responses), responses);

        if (req.Format == ReviewFormat.Html)
        {
            HttpContext.Response.Headers.ApplyHtmlReportHeaders();
            await Send.StringAsync(
                ReviewHtmlReport.Render(batch, req.Files.Select(f => (f.Code, f.ChangedLines)).ToList()),
                StatusCodes.Status200OK,
                ReviewHtmlReport.ContentType,
                ct);
            return;
        }

        await Send.OkAsync(batch, ct);
    }

    /// <summary>整批的檔案數與問題數，例如「共 3 個檔案，5 項問題（Error 0、Warning 3、Info 2），2 個檔案有問題。」</summary>
    internal static string Summarize(IReadOnlyList<ReviewResponse> reviews)
    {
        var findings = reviews.SelectMany(r => r.Findings).ToList();
        if (findings.Count == 0)
        {
            return $"共 {reviews.Count} 個檔案，沒有發現問題。";
        }

        return $"共 {reviews.Count} 個檔案，{findings.Count} 項問題（Error {Count(FindingSeverity.Error)}、Warning {Count(FindingSeverity.Warning)}、" +
            $"Info {Count(FindingSeverity.Info)}），{reviews.Count(r => r.Findings.Count > 0)} 個檔案有問題。";

        int Count(FindingSeverity severity) => findings.Count(f => f.Severity == severity);
    }
}
