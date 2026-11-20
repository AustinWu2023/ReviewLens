using System.Text.Json;
using ReviewLens.Application.Knowledge;

namespace ReviewLens.Infrastructure.Knowledge;

/// <summary>讀取 datasets/microsoft-docs/sources.json（建置時複製到輸出目錄的 Knowledge/sources.json）。</summary>
public sealed class JsonKnowledgeSourceCatalog : IKnowledgeSourceCatalog
{
    public static readonly string DefaultPath = Path.Combine(AppContext.BaseDirectory, "Knowledge", "sources.json");

    private readonly Dictionary<string, KnowledgeSource> _sources;

    private JsonKnowledgeSourceCatalog(string revision, IEnumerable<KnowledgeSource> sources)
    {
        Revision = revision;
        _sources = sources.ToDictionary(s => s.Path, StringComparer.Ordinal);
    }

    public string Revision { get; }

    public IReadOnlyCollection<KnowledgeSource> Sources => _sources.Values;

    public static JsonKnowledgeSourceCatalog Load(string path)
    {
        if (!File.Exists(path))
        {
            throw new FileNotFoundException($"找不到文件白名單：{path}", path);
        }

        using var stream = File.OpenRead(path);
        var file = JsonSerializer.Deserialize<SourcesFile>(stream, new JsonSerializerOptions(JsonSerializerDefaults.Web))
            ?? throw new InvalidOperationException($"文件白名單格式錯誤：{path}");

        return new JsonKnowledgeSourceCatalog(
            file.Revision,
            file.Documents.Select(d => new KnowledgeSource(d.Path, d.LearnUrl, d.Category, d.RuleId)));
    }

    public KnowledgeSource? Find(string sourcePath) => _sources.GetValueOrDefault(sourcePath);

    public IReadOnlyList<KnowledgeSource> FindByRuleId(string ruleId) =>
        _sources.Values.Where(s => string.Equals(s.RuleId, ruleId, StringComparison.OrdinalIgnoreCase)).ToList();

    private sealed record SourcesFile(string Repository, string Revision, IReadOnlyList<SourceEntry> Documents);

    private sealed record SourceEntry(string Path, string LearnUrl, string Category, string? RuleId);
}
