using System.Text.Json;
using FastEndpoints;
using FluentValidation.Results;
using ReviewLens.Application.Knowledge.ImportDocument;

namespace ReviewLens.Api.Knowledge.ImportDocument;

public sealed class ImportDocumentEndpoint(ImportDocumentHandler handler)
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
            s.Description = "只接受白名單（datasets/microsoft-docs/sources.json）內的 dotnet/docs 文件，SourceUrl 必須與白名單記錄一致。清除 DocFX 語法後依 H2/H3 標題切塊，並以 bge-m3 產生向量（需要 PostgreSQL 與 Ollama，否則存在記憶體）。以 SourcePath 判斷是否為同一份文件：內容雜湊相同時略過（Unchanged），不同時取代舊版（Updated）。";
            s.ExampleRequest = new ImportDocumentRequest(
                Title: "Naming Guidelines",
                SourceUrl: "https://learn.microsoft.com/dotnet/standard/design-guidelines/naming-guidelines",
                Content: "# Naming Guidelines\n\n## Capitalization conventions\n\nUse PascalCase for type names, including class names.\n\n## General naming conventions\n\nChoose easily readable identifier names.",
                SourcePath: "docs/standard/design-guidelines/naming-guidelines.md",
                SourceRevision: "8d8e9f14169b9095e87ef443889c4b66b158e94e",
                Category: "Naming");
            s.Responses[200] = "匯入結果";
            s.Responses[400] = "輸入驗證失敗，或文件不在白名單內";
        });
    }

    public override async Task HandleAsync(ImportDocumentRequest req, CancellationToken ct)
    {
        ImportDocumentResult result;
        try
        {
            result = await handler.HandleAsync(ImportDocumentMapper.ToCommand(req), ct);
        }
        catch (KnowledgeSourceNotAllowedException ex)
        {
            AddError(new ValidationFailure(JsonNamingPolicy.CamelCase.ConvertName(ex.Field), ex.Message));
            ThrowIfAnyErrors();
            return;
        }

        await Send.OkAsync(ImportDocumentMapper.ToResponse(result), ct);
    }
}
