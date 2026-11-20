using FastEndpoints;
using ReviewLens.Application.Knowledge;

namespace ReviewLens.Api.Features.Knowledge.ImportDocument;

public sealed class ImportDocumentEndpoint(KnowledgeService knowledgeService)
    : Endpoint<ImportDocumentRequest, ImportDocumentResponse>
{
    public override void Configure()
    {
        Post("/api/knowledge/import");
        AllowAnonymous();
        Description(b => b.WithTags("Knowledge").ProducesProblemDetails(400));
        Summary(s =>
        {
            s.Summary = "匯入官方 Markdown 文件到知識庫";
            s.Description = "依 H2/H3 標題切塊。以 (SourceUrl, SourceRevision) 判斷重複，內容雜湊相同時略過。目前存在記憶體中，尚未產生 Embedding。";
            s.ExampleRequest = new ImportDocumentRequest
            {
                Title = "Naming Guidelines",
                SourceUrl = "https://learn.microsoft.com/dotnet/standard/design-guidelines/naming-guidelines",
                SourceRevision = "main",
                Category = "Naming",
                Content = "# Naming Guidelines\n\n## Capitalization conventions\n\nUse PascalCase for type names, including class names.\n\n## General naming conventions\n\nChoose easily readable identifier names.",
            };
            s.Responses[200] = "匯入結果";
            s.Responses[400] = "輸入驗證失敗";
        });
    }

    public override async Task HandleAsync(ImportDocumentRequest req, CancellationToken ct)
    {
        var result = await knowledgeService.ImportAsync(
            new ImportDocumentCommand(
                req.Title,
                req.SourceUrl,
                req.Content,
                req.SourcePath,
                req.SourceRevision,
                req.Category,
                req.RuleId,
                req.TargetFramework),
            ct);

        await Send.OkAsync(
            new ImportDocumentResponse
            {
                DocumentId = result.DocumentId,
                Outcome = result.Outcome,
                ChunkCount = result.ChunkCount,
                ContentHash = result.ContentHash,
            },
            ct);
    }
}
