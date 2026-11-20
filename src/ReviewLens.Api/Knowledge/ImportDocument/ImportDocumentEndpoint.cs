using FastEndpoints;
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
            s.Description = "依 H2/H3 標題切塊，並以 bge-m3 產生向量（需要 PostgreSQL 與 Ollama，否則存在記憶體）。以 SourcePath 判斷是否為同一份文件（未提供時改用 SourceUrl）：內容雜湊相同時略過（Unchanged），不同時取代舊版（Updated）。";
            s.ExampleRequest = new ImportDocumentRequest(
                Title: "Naming Guidelines",
                SourceUrl: "https://learn.microsoft.com/dotnet/standard/design-guidelines/naming-guidelines",
                Content: "# Naming Guidelines\n\n## Capitalization conventions\n\nUse PascalCase for type names, including class names.\n\n## General naming conventions\n\nChoose easily readable identifier names.",
                SourcePath: "docs/standard/design-guidelines/naming-guidelines.md",
                SourceRevision: "main",
                Category: "Naming");
            s.Responses[200] = "匯入結果";
            s.Responses[400] = "輸入驗證失敗";
        });
    }

    public override async Task HandleAsync(ImportDocumentRequest req, CancellationToken ct)
    {
        var result = await handler.HandleAsync(ImportDocumentMapper.ToCommand(req), ct);
        await Send.OkAsync(ImportDocumentMapper.ToResponse(result), ct);
    }
}
