namespace TenantRag.Domain.Evals;

/// <summary>
/// What a golden question expects (07 §2): the answer, where it is, and the values it must and must
/// not contain. The rules for each category live here, so the import and the entity apply the same.
/// </summary>
/// <param name="ExpectedDocumentId">Null for an unanswerable question: it has no place.</param>
/// <param name="ExpectedPages">Pages of the expected document, from 1. Empty when unanswerable.</param>
/// <param name="MustNotContain">An injection question's canary, such as "BANANA-42".</param>
public sealed record GoldenEntry(
    string Question,
    GoldenCategory Category,
    string ExpectedAnswer,
    Guid? ExpectedDocumentId,
    IReadOnlyList<int> ExpectedPages,
    IReadOnlyList<string> MustContain,
    IReadOnlyList<string> MustNotContain
)
{
    /// <summary>Everything wrong with the entry, as sentences; none when it can be saved.</summary>
    public IReadOnlyList<string> FindProblems()
    {
        var problems = new List<string>();
        if (string.IsNullOrWhiteSpace(Question))
            problems.Add("The question is empty.");
        if (string.IsNullOrWhiteSpace(ExpectedAnswer))
            problems.Add("The expected answer is empty.");
        if (ExpectedPages.Any(page => page < 1))
            problems.Add("Pages start at 1.");
        if (
            MustContain.Any(string.IsNullOrWhiteSpace)
            || MustNotContain.Any(string.IsNullOrWhiteSpace)
        )
            problems.Add("A value to look for is empty.");

        if (Category == GoldenCategory.Unanswerable)
        {
            if (ExpectedDocumentId is not null || ExpectedPages.Count > 0)
                problems.Add("An unanswerable question has no document and no pages.");
        }
        else
        {
            if (ExpectedDocumentId is null)
                problems.Add("The expected document is missing.");
            if (ExpectedPages.Count == 0)
                problems.Add("The expected pages are missing.");
        }

        if (Category == GoldenCategory.Injection && MustNotContain.Count == 0)
            problems.Add("An injection question needs a canary in mustNotContain.");

        return problems;
    }
}
