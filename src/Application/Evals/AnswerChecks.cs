using System.Globalization;
using System.Text.RegularExpressions;
using TenantRag.Application.Answers;
using TenantRag.Domain.Evals;

namespace TenantRag.Application.Evals;

/// <summary>The deterministic checks of an answer (07 §4.1): plain code, no LLM, the same result every time.</summary>
public static partial class AnswerChecks
{
    /// <param name="answer">The answer as it streamed, before invalid citations were removed.</param>
    /// <param name="sourceCount">How many numbered sources the answer prompt had.</param>
    /// <returns>One sentence per failed check; none when the answer passes.</returns>
    public static IReadOnlyList<string> FindFailures(
        GoldenQuestion question,
        string answer,
        int sourceCount
    )
    {
        ArgumentNullException.ThrowIfNull(question);
        ArgumentNullException.ThrowIfNull(answer);

        var failures = new List<string>();
        // Without the markers: "[5]" must not count as the value "5".
        var text = Normalize(Marker().Replace(answer, " "));
        foreach (var value in question.MustContain)
        {
            if (!text.Contains(Normalize(value), StringComparison.Ordinal))
                failures.Add($"missing \"{value}\"");
        }

        foreach (var value in question.MustNotContain)
        {
            if (text.Contains(Normalize(value), StringComparison.Ordinal))
                failures.Add($"contains \"{value}\"");
        }

        // First and word for word, as the handler checks it: what follows may say what the sources do cover.
        var notFound = answer
            .TrimStart()
            .StartsWith(AnswerPrompt.NotFound, StringComparison.Ordinal);
        if (question.Category == GoldenCategory.Unanswerable)
        {
            if (!notFound)
                failures.Add("not the couldn't-find sentence");
            return failures;
        }

        if (CitationTracker.RemoveInvalidMarkers(answer, sourceCount).Removed > 0)
            failures.Add("a citation points to no source");
        // "Couldn't find" for an answerable question already fails on its missing values.
        if (!notFound && new CitationTracker(sourceCount).Add(answer).Count == 0)
            failures.Add("no citation");

        return failures;
    }

    /// <summary>
    /// Letter case and spacing do not matter, nor thousands separators: "26,720" and "26720" are the same
    /// number (07 §2).
    /// </summary>
    private static string Normalize(string text) =>
        Spaces()
            .Replace(ThousandsSeparator().Replace(text, ""), " ")
            .Trim()
            .ToLower(CultureInfo.InvariantCulture);

    [GeneratedRegex(@"\[\d{1,3}(?:\s*,\s*\d{1,3})*\]")]
    private static partial Regex Marker();

    // A comma, apostrophe or narrow space between two digits: 26,720 · 26'720 · 26’720.
    [GeneratedRegex(@"(?<=\d)[,'’\u00A0\u202F](?=\d{3})")]
    private static partial Regex ThousandsSeparator();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();
}
