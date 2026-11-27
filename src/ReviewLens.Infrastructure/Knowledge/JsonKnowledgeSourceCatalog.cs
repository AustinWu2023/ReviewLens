using System.Text.Json;
using ReviewLens.Application.Knowledge;

namespace ReviewLens.Infrastructure.Knowledge;

/// <summary>讀取 datasets/microsoft-docs/sources.json（建置時複製到輸出目錄的 Knowledge/sources.json）。</summary>
public sealed class JsonKnowledgeSourceCatalog : IKnowledgeSourceCatalog
{
    public static readonly string DefaultPath = Path.Combine(AppContext.BaseDirectory, "Knowledge", "sources.json");

    private readonly Dictionary<string, KnowledgeSource> _sources;

    private JsonKnowledgeSourceCatalog(IReadOnlyList<KnowledgeRepository> repositories, IEnumerable<KnowledgeSource> sources)
    {
        Repositories = repositories;
        _sources = sources.ToDictionary(s => s.Path, StringComparer.Ordinal);
    }

    public IReadOnlyList<KnowledgeRepository> Repositories { get; }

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

        var repositories = file.Repositories.Select(r => new KnowledgeRepository(r.Name, r.Url, r.Revision, r.License, r.Directory)).ToList();
        var unknown = file.Documents.Select(d => d.Repository).Except(repositories.Select(r => r.Name), StringComparer.Ordinal).ToList();
        if (unknown.Count > 0)
        {
            throw new InvalidOperationException($"文件白名單引用了未定義的 Repository：{string.Join("、", unknown)}");
        }

        return new JsonKnowledgeSourceCatalog(
            repositories,
            file.Documents.Select(d => new KnowledgeSource(d.Path, d.LearnUrl, d.Category, d.RuleId, d.Repository)));
    }

    public KnowledgeSource? Find(string sourcePath) => _sources.GetValueOrDefault(sourcePath);

    public IReadOnlyList<KnowledgeSource> FindByRuleId(string ruleId) =>
        _sources.Values.Where(s => string.Equals(s.RuleId, ruleId, StringComparison.OrdinalIgnoreCase)).ToList();

    private sealed record SourcesFile(IReadOnlyList<RepositoryEntry> Repositories, IReadOnlyList<SourceEntry> Documents);

    private sealed record RepositoryEntry(string Name, string Url, string Revision, string License, string Directory);

    private sealed record SourceEntry(string Repository, string Path, string LearnUrl, string Category, string? RuleId);
}
