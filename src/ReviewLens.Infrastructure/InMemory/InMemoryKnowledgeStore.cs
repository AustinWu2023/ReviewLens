using System.Globalization;
using System.Text;
using ReviewLens.Application.Abstractions;
using ReviewLens.Domain.Knowledge;

namespace ReviewLens.Infrastructure.InMemory;

/// <summary>
/// 暫時性的知識庫：以記憶體保存文件，用關鍵字比對做檢索（英文以單字、中日韓文字以雙字切詞）。
/// 之後由 bge-m3 Embedding + pgvector 的實作取代。
/// </summary>
public sealed class InMemoryKnowledgeStore : IKnowledgeRepository, IKnowledgeRetriever
{
    private readonly Lock _gate = new();
    private readonly Dictionary<Guid, KnowledgeDocument> _documents = [];

    public string Mode => "InMemoryKeyword";

    public Task<KnowledgeDocument?> FindBySourceAsync(string sourceUrl, string? sourceRevision, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            var match = _documents.Values.FirstOrDefault(d =>
                string.Equals(d.SourceUrl, sourceUrl, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(d.SourceRevision, sourceRevision, StringComparison.Ordinal));
            return Task.FromResult(match);
        }
    }

    public Task SaveAsync(KnowledgeDocument document, KnowledgeDocument? replaces, CancellationToken cancellationToken)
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

    public Task<IReadOnlyList<KnowledgeSearchHit>> SearchAsync(string query, int topK, CancellationToken cancellationToken)
    {
        var queryTokens = Tokenize(query);
        if (queryTokens.Count == 0)
        {
            return Task.FromResult<IReadOnlyList<KnowledgeSearchHit>>([]);
        }

        List<KnowledgeDocument> snapshot;
        lock (_gate)
        {
            snapshot = [.. _documents.Values];
        }

        var hits = snapshot
            .SelectMany(document => document.Chunks.Select(chunk => (document, chunk)))
            .Select(x =>
            {
                var chunkTokens = Tokenize($"{x.document.Title} {x.chunk.Heading} {x.chunk.Content}");
                var matched = queryTokens.Count(chunkTokens.Contains);
                var score = Math.Round((double)matched / queryTokens.Count, 4);
                return new KnowledgeSearchHit(
                    x.chunk.Id,
                    x.document.Id,
                    x.document.Title,
                    x.chunk.Heading,
                    x.chunk.Content,
                    x.document.SourceUrl,
                    x.document.RuleId,
                    score);
            })
            .Where(hit => hit.Score > 0)
            .OrderByDescending(hit => hit.Score)
            .Take(topK)
            .ToList();

        return Task.FromResult<IReadOnlyList<KnowledgeSearchHit>>(hits);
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
