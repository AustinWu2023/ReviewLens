using System.Globalization;
using System.Text;
using ReviewLens.Application.Knowledge;
using ReviewLens.Application.Knowledge.SearchKnowledge;
using ReviewLens.Domain.Knowledge;

namespace ReviewLens.Infrastructure.Knowledge;

/// <summary>
/// 記憶體版本的知識庫：以記憶體保存文件，用關鍵字比對做檢索（英文以單字、中日韓文字以雙字切詞）。
/// 沒有同時設定 PostgreSQL 與 Ollama 時使用（例如測試環境）；兩者都設定時改用 pgvector。
/// </summary>
public sealed class InMemoryKnowledgeStore : IKnowledgeRepository, IKnowledgeRetriever, IGuidelineSectionCatalog
{
    private readonly Lock _gate = new();
    private readonly Dictionary<KnowledgeDocumentId, KnowledgeDocument> _documents = [];

    public const string Mode = "InMemoryKeyword";

    public Task<KnowledgeDocument?> FindBySourceKeyAsync(string sourceKey, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            var match = _documents.Values.FirstOrDefault(d => string.Equals(d.SourceKey, sourceKey, StringComparison.Ordinal));
            return Task.FromResult(match);
        }
    }

    /// <remarks>記憶體版本只做關鍵字比對，不保存向量。</remarks>
    public Task SaveAsync(KnowledgeDocument document, KnowledgeDocument? replaces, ChunkEmbeddings? embeddings, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            if (replaces is not null)
            {
                _documents.Remove(replaces.Id);
            }

            _documents[document.Id] = document;
        }

        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<GuidelineSection>> ListSectionsAsync(KnowledgeSearchFilter? filter, CancellationToken cancellationToken)
    {
        List<KnowledgeDocument> snapshot;
        lock (_gate)
        {
            snapshot = [.. _documents.Values.Where(d => d.SourcePath is not null &&
                (filter is null || filter.MatchesDocument(d.SourcePath, d.Category, d.RuleId?.Value, KnowledgeMetadataMapper.ToKind(d.Kind), d.TargetFramework)))];
        }

        IReadOnlyList<GuidelineSection> sections = snapshot
            .OrderBy(d => d.SourcePath, StringComparer.Ordinal)
            .SelectMany(d => d.Chunks
                .Where(c => c.Heading is not null)
                .OrderBy(c => c.ChunkIndex)
                .Select(c => new GuidelineSection(d.SourcePath!, d.Title, c.Heading!)))
            .Distinct()
            .ToList();
        return Task.FromResult(sections);
    }

    public Task<SearchKnowledgeResult> SearchAsync(
        string query, int topK, RetrievalStrategy? strategy, KnowledgeSearchFilter? filter, CancellationToken cancellationToken)
    {
        if (strategy is not null and not RetrievalStrategy.Keyword)
        {
            throw new RetrievalStrategyNotSupportedException(strategy.Value, Mode);
        }

        var queryTokens = Tokenize(query);
        if (queryTokens.Count == 0)
        {
            return Task.FromResult(new SearchKnowledgeResult(Mode, []));
        }

        List<KnowledgeDocument> snapshot;
        lock (_gate)
        {
            snapshot = [.. _documents.Values.Where(d =>
                filter is null || filter.MatchesDocument(d.SourcePath, d.Category, d.RuleId?.Value, KnowledgeMetadataMapper.ToKind(d.Kind), d.TargetFramework))];
        }

        var hits = snapshot
            .SelectMany(document => document.Chunks.Select(chunk => (document, chunk)))
            .Where(x => filter is null || filter.MatchesChunk(KnowledgeMetadataMapper.ToStrength(x.chunk.Strength)))
            .Select(x =>
            {
                var chunkTokens = Tokenize($"{x.document.Title} {x.chunk.Heading} {x.chunk.Content}");
                var matched = queryTokens.Count(chunkTokens.Contains);
                var score = Math.Round((double)matched / queryTokens.Count, 4);
                return new KnowledgeSearchHit(
                    x.chunk.Id.Value,
                    x.document.Id.Value,
                    x.document.Title,
                    x.chunk.Heading,
                    x.chunk.Content,
                    x.document.SourceUrl.OriginalString,
                    x.document.RuleId?.Value,
                    score,
                    x.document.Category,
                    KnowledgeMetadataMapper.ToKind(x.document.Kind),
                    KnowledgeMetadataMapper.ToStrength(x.chunk.Strength),
                    x.document.TargetFramework);
            })
            .Where(hit => hit.Score > 0)
            .OrderByDescending(hit => hit.Score)
            .Take(topK)
            .ToList();

        return Task.FromResult(new SearchKnowledgeResult(Mode, hits));
    }

    private static HashSet<string> Tokenize(string text)
    {
        var tokens = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var word = new StringBuilder();
        char? previousCjk = null;

        foreach (var c in text)
        {
            if (IsCjk(c))
            {
                AddWord(tokens, word);
                if (previousCjk is { } p)
                {
                    tokens.Add(string.Concat(p, c));
                }

                previousCjk = c;
                continue;
            }

            previousCjk = null;
            if (char.IsLetterOrDigit(c))
            {
                word.Append(char.ToLowerInvariant(c));
            }
            else
            {
                AddWord(tokens, word);
            }
        }

        AddWord(tokens, word);
        return tokens;
    }

    private static void AddWord(HashSet<string> tokens, StringBuilder word)
    {
        if (word.Length >= 2)
        {
            tokens.Add(word.ToString());
        }

        word.Clear();
    }

    private static bool IsCjk(char c) =>
        char.GetUnicodeCategory(c) == UnicodeCategory.OtherLetter && c >= '⺀';
}
