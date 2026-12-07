using FastEndpoints;
using FluentValidation;

namespace ReviewLens.Api.Reviews.CreateReviewBatch;

public sealed class CreateReviewBatchValidator : Validator<CreateReviewBatchRequest>
{
    /// <summary>一次最多幾個檔案：開啟 AI 時每個檔案約 15 秒，數量太多請求會過久。</summary>
    public const int MaxFiles = 20;

    /// <summary>所有檔案的程式碼總長度上限（每個檔案另有 <see cref="ReviewInputRules.MaxCodeLength"/> 的上限）。</summary>
    public const int MaxTotalCodeLength = 300_000;

    public CreateReviewBatchValidator()
    {
        RuleFor(x => x.Files)
            .Cascade(CascadeMode.Stop)
            .NotEmpty()
            .WithMessage("files 至少要有一個檔案。")
            .Must(files => files.Count <= MaxFiles)
            .WithMessage($"files 最多 {MaxFiles} 個檔案。")
            .Must(files => files.Where(f => f?.Code is not null).Sum(f => (long)f.Code.Length) <= MaxTotalCodeLength)
            .WithMessage($"所有檔案的程式碼總長度不可超過 {MaxTotalCodeLength:N0} 字元。")
            .Must(files => files.Where(f => f?.FileName is not null).GroupBy(f => f.FileName, StringComparer.OrdinalIgnoreCase).All(g => g.Count() == 1))
            .WithMessage("同一批次中的檔案名稱不可重複（不分大小寫）。");

        RuleForEach(x => x.Files)
            .NotNull()
            .SetValidator(new ReviewFileRules<ReviewFileRequest>());

        Include(new ProjectSettingsRules<CreateReviewBatchRequest>());

        RuleFor(x => x.TargetFramework)
            .Must(ReviewInputRules.IsValidTargetFramework)
            .WithMessage(ReviewInputRules.TargetFrameworkMessage);

        RuleFor(x => x.Format)
            .IsInEnum()
            .WithMessage("format 只能是 json 或 html。");

        RuleFor(x => x.Debug)
            .Equal(false)
            .When(x => x.Format == ReviewFormat.Html)
            .WithMessage("debug 只支援 JSON 格式（format=json）。");
    }
}
