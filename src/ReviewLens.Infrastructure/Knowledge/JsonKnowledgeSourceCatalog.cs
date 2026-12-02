using System.Text.Json;
using System.Text.Json.Serialization;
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
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() }, RespectRequiredConstructorParameters = true };
        var file = JsonSerializer.Deserialize<SourcesFile>(stream, options)
            ?? throw new InvalidOperationException($"文件白名單格式錯誤：{path}");

        var repositories = file.Repositories.Select(r => new KnowledgeRepository(r.Name, r.Url, r.Revision, r.License, r.Directory)).ToList();
        var unknown = file.Documents.Select(d => d.Repository).Except(repositories.Select(r => r.Name), StringComparer.Ordinal).ToList();
        if (unknown.Count > 0)
        {
            throw new InvalidOperationException($"文件白名單引用了未定義的 Repository：{string.Join("、", unknown)}");
        }

        // 規則類型與規則編號必須一致（與 KnowledgeDocument 的規則相同），在載入白名單時就擋下，避免匯入時才失敗。
        var mismatched = file.Documents.Where(d => (d.Kind == GuidelineKind.AnalyzerRule) != (d.RuleId is not null)).Select(d => d.Path).ToList();
        if (mismatched.Count > 0)
        {
            throw new InvalidOperationException($"文件白名單的 kind 與 ruleId 不一致（AnalyzerRule 必須有 ruleId，其他類型不能有）：{string.Join("、", mismatched)}");
        }

        return new JsonKnowledgeSourceCatalog(
            repositories,
            file.Documents.Select(d => new KnowledgeSource(d.Path, d.LearnUrl, d.Category, d.RuleId, d.Repository, d.Kind, d.TargetFramework)));
    }

    public KnowledgeSource? Find(string sourcePath) => _sources.GetValueOrDefault(sourcePath);

    private sealed record SourcesFile(IReadOnlyList<RepositoryEntry> Repositories, IReadOnlyList<SourceEntry> Documents);

    private sealed record RepositoryEntry(string Name, string Url, string Revision, string License, string Directory);

    private sealed record SourceEntry(
        string Repository, string Path, string LearnUrl, string Category, string? RuleId, GuidelineKind Kind, string? TargetFramework = null);
}
