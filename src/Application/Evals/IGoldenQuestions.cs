using TenantRag.Domain.Evals;

namespace TenantRag.Application.Evals;

/// <summary>The tenant's golden set (07 §2): imported from a golden file, listed for the evals page.</summary>
public interface IGoldenQuestions
{
    /// <summary>
    /// Makes the tenant's golden set what the file says: new keys are added, known keys changed, and
    /// keys no longer in the file removed. Nothing is saved when the file has a problem.
    /// </summary>
    Task<GoldenImport> ImportAsync(
        IReadOnlyList<GoldenQuestionInput> questions,
        CancellationToken cancellationToken
    );

    /// <summary>The tenant's golden questions, by key.</summary>
    Task<IReadOnlyList<GoldenQuestionView>> ListAsync(CancellationToken cancellationToken);
}

/// <summary>
/// One entry of a golden file (tests/golden/*.json) as written: the document by its file name.
/// Anything can be missing here; <see cref="GoldenSet.Check"/> says what is.
/// </summary>
public sealed record GoldenQuestionInput(
    string? Key,
    string? Question,
    GoldenCategory Category,
    string? ExpectedAnswer,
    string? ExpectedDocument,
    IReadOnlyList<int>? ExpectedPages,
    IReadOnlyList<string>? MustContain,
    IReadOnlyList<string>? MustNotContain
);

/// <summary>What an import did, or why it did nothing.</summary>
/// <param name="Problems">One sentence per problem, starting with the question's key. Empty when saved.</param>
public sealed record GoldenImport(
    int Added,
    int Changed,
    int Unchanged,
    int Removed,
    IReadOnlyList<string> Problems
)
{
    public static GoldenImport Failed(IReadOnlyList<string> problems) => new(0, 0, 0, 0, problems);
}

/// <param name="ExpectedDocument">The document's file name; null when unanswerable.</param>
public sealed record GoldenQuestionView(
    Guid Id,
    string Key,
    string Question,
    GoldenCategory Category,
    string ExpectedAnswer,
    string? ExpectedDocument,
    IReadOnlyList<int> ExpectedPages,
    IReadOnlyList<string> MustContain,
    IReadOnlyList<string> MustNotContain
);
