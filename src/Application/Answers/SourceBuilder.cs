using TenantRag.Domain.Chunks;

namespace TenantRag.Application.Answers;

/// <summary>Turns the best child chunks into numbered parent sources (04 §4, steps 2-4).</summary>
public static class SourceBuilder
{
    /// <summary>Keeps the prompt small and the answer fast: ~6 sections of ~1,000 tokens at most.</summary>
    public const int MaxTokens = 6_000;

    /// <param name="childrenBestFirst">The reranked children, best first.</param>
    /// <param name="parents">Their parent chunks, by id.</param>
    /// <param name="documentNames">File names, by document id.</param>
    public static IReadOnlyList<Source> Build(
        IReadOnlyList<Chunk> childrenBestFirst,
        IReadOnlyDictionary<Guid, Chunk> parents,
        IReadOnlyDictionary<Guid, string> documentNames,
        int maxTokens = MaxTokens
    )
    {
        var sources = new List<(Chunk Parent, List<SourceMatch> Matches)>();
        var tokens = 0;

        foreach (var child in childrenBestFirst)
        {
            if (
                child.ParentId is not { } parentId
                || !parents.TryGetValue(parentId, out var parent)
            )
                continue;

            var match = new SourceMatch(child.Id, child.BoundingBoxes);
            var existing = sources.FindIndex(s => s.Parent.Id == parentId);
            if (existing >= 0)
            {
                // Two children of one section: one source, both highlighted.
                sources[existing].Matches.Add(match);
                continue;
            }

            // Over the cap: drop this lower-ranked section, but always keep the best one.
            if (sources.Count > 0 && tokens + parent.TokenCount > maxTokens)
                continue;

            sources.Add((parent, [match]));
            tokens += parent.TokenCount;
        }

        return
        [
            .. sources.Select(
                (s, index) =>
                    new Source(
                        index + 1,
                        s.Parent.DocumentId,
                        documentNames.GetValueOrDefault(s.Parent.DocumentId, "document.pdf"),
                        s.Parent.PageStart,
                        s.Parent.PageEnd,
                        s.Parent.Content,
                        s.Matches
                    )
            ),
        ];
    }
}
