using System.Text.RegularExpressions;
using ReviewLens.Domain.Common;

namespace ReviewLens.Domain.Knowledge;

/// <summary>匯入的官方文件（Aggregate Root），擁有其切塊片段。</summary>
public sealed partial class KnowledgeDocument : Entity<KnowledgeDocumentId>
{
    private readonly List<KnowledgeChunk> _chunks = [];

    private KnowledgeDocument(KnowledgeDocumentId id, string title, Uri sourceUrl, ContentHash contentHash, DateTimeOffset importedAt)
        : base(id)
    {
        SourceKey = sourceUrl.AbsoluteUri;
        Title = title;
        SourceUrl = sourceUrl;
        ContentHash = contentHash;
        ImportedAt = importedAt;
    }

    public string Title { get; }

    public Uri SourceUrl { get; }

    public string? SourcePath { get; private init; }

    /// <summary>
    /// 判斷「是否為同一份文件」的鍵：有 Repository 路徑時用路徑，否則用來源 URL。
    /// 版本（<see cref="SourceRevision"/>）不在鍵內，同一路徑的新版本會取代舊版。
    /// </summary>
    public string SourceKey { get; private init; }

    /// <summary>Git commit 或版本識別。</summary>
    public string? SourceRevision { get; private init; }

    public string? Category { get; private init; }

    public RuleId? RuleId { get; private init; }

    /// <summary>最低適用的目標框架（netX.Y），例如 HybridCache 為 net9.0；null 表示不限版本。</summary>
    public string? TargetFramework { get; private init; }

    /// <summary>規則類型；<see cref="GuidelineKind.AnalyzerRule"/> 一定有 <see cref="RuleId"/>，其他類型一定沒有。</summary>
    public GuidelineKind Kind { get; private init; }

    public ContentHash ContentHash { get; }

    public DateTimeOffset ImportedAt { get; }

    public IReadOnlyList<KnowledgeChunk> Chunks => _chunks;

    public static KnowledgeDocument Create(
        string title,
        string sourceUrl,
        ContentHash contentHash,
        DateTimeOffset importedAt,
        string? sourcePath = null,
        string? sourceRevision = null,
        string? category = null,
        RuleId? ruleId = null,
        string? targetFramework = null,
        GuidelineKind? kind = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        ArgumentNullException.ThrowIfNull(contentHash);

        // 未指定時依規則編號推定：有規則編號的是 Analyzer 規則頁，其他視為官方建議。
        kind ??= ruleId is null ? GuidelineKind.DesignGuideline : GuidelineKind.AnalyzerRule;
        if (!Enum.IsDefined(kind.Value))
        {
            throw new DomainException($"未知的規則類型：{kind}。");
        }

        if ((kind == GuidelineKind.AnalyzerRule) != (ruleId is not null))
        {
            throw new DomainException("Analyzer 規則文件必須有規則編號，其他類型的文件不能有規則編號。");
        }

        targetFramework = string.IsNullOrWhiteSpace(targetFramework) ? null : targetFramework.Trim();
        if (targetFramework is not null && !TargetFrameworkPattern().IsMatch(targetFramework))
        {
            throw new DomainException("目標框架格式應為 netX.Y，例如 net9.0。");
        }

        if (!Uri.TryCreate(sourceUrl, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
        {
            throw new DomainException("來源必須是完整的 http(s) URL。");
        }

        sourcePath = string.IsNullOrWhiteSpace(sourcePath) ? null : sourcePath.Trim();

        return new KnowledgeDocument(KnowledgeDocumentId.New(), title, uri, contentHash, importedAt)
        {
            SourcePath = sourcePath,
            SourceKey = sourcePath ?? uri.AbsoluteUri,
            SourceRevision = sourceRevision,
            Category = category,
            RuleId = ruleId,
            TargetFramework = targetFramework,
            Kind = kind.Value,
        };
    }

    /// <summary>新增一個切塊片段；順序依呼叫順序編號，規範強度由內容的 ✔️／❌ 標記辨識。</summary>
    public KnowledgeChunk AddChunk(string? heading, string content)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(content);
        var chunk = new KnowledgeChunk(KnowledgeChunkId.New(), Id, _chunks.Count, heading, content, GuidelineStrengths.Detect(content));
        _chunks.Add(chunk);
        return chunk;
    }

    [GeneratedRegex(@"^net\d+\.\d+$")]
    private static partial Regex TargetFrameworkPattern();
}
