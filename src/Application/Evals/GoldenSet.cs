using TenantRag.Domain.Evals;

namespace TenantRag.Application.Evals;

/// <summary>A document of the tenant, as far as a golden file needs it.</summary>
/// <param name="PageCount">Null until the parser has read the document.</param>
public sealed record GoldenDocument(Guid Id, string FileName, int? PageCount);

/// <summary>A golden file checked against the tenant's documents.</summary>
/// <param name="Entries">Each question by its key, with its document found. Empty when there are problems.</param>
public sealed record GoldenSetCheck(
    IReadOnlyDictionary<string, GoldenEntry> Entries,
    IReadOnlyList<string> Problems
);

public static class GoldenSet
{
    /// <summary>
    /// Finds every problem at once, so one import shows the whole list to fix: missing keys and
    /// duplicates, documents the tenant does not have (or has twice), pages after the last page, and
    /// the category rules of <see cref="GoldenEntry"/>.
    /// </summary>
    public static GoldenSetCheck Check(
        IReadOnlyList<GoldenQuestionInput> questions,
        IReadOnlyList<GoldenDocument> documents
    )
    {
        var problems = new List<string>();
        var entries = new Dictionary<string, GoldenEntry>(StringComparer.Ordinal);
        var keys = new HashSet<string>(StringComparer.Ordinal);
        // File names as the Documents page shows them; letter case must match too.
        var byName = documents.ToLookup(d => d.FileName, StringComparer.Ordinal);

        for (var i = 0; i < questions.Count; i++)
        {
            var input = questions[i];
            var key = input.Key?.Trim();
            if (string.IsNullOrEmpty(key))
            {
                problems.Add($"Question {i + 1}: the key is missing.");
                continue;
            }
            if (!keys.Add(key))
            {
                problems.Add($"{key}: the key is used twice.");
                continue;
            }

            var pages = input.ExpectedPages ?? [];
            Guid? documentId = null;
            if (!string.IsNullOrWhiteSpace(input.ExpectedDocument))
            {
                var matches = byName[input.ExpectedDocument.Trim()].ToList();
                if (matches.Count != 1)
                {
                    problems.Add(
                        matches.Count == 0
                            ? $"{key}: there is no document \"{input.ExpectedDocument}\"."
                            : $"{key}: {matches.Count} documents are called \"{input.ExpectedDocument}\"."
                    );
                    continue;
                }

                var document = matches[0];
                documentId = document.Id;
                var tooFar = pages.Where(p => p > document.PageCount).ToList();
                if (tooFar.Count > 0)
                {
                    problems.Add(
                        $"{key}: page {string.Join(", ", tooFar)} is after the last page ({document.PageCount}) of \"{document.FileName}\"."
                    );
                }
            }

            var entry = new GoldenEntry(
                input.Question ?? "",
                input.Category,
                input.ExpectedAnswer ?? "",
                documentId,
                pages,
                input.MustContain ?? [],
                input.MustNotContain ?? []
            );
            problems.AddRange(entry.FindProblems().Select(problem => $"{key}: {problem}"));
            entries[key] = entry;
        }

        return problems.Count > 0
            ? new GoldenSetCheck(new Dictionary<string, GoldenEntry>(), problems)
            : new GoldenSetCheck(entries, problems);
    }
}
