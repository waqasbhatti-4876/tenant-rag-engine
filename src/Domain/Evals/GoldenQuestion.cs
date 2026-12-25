using TenantRag.Domain.Common;

namespace TenantRag.Domain.Evals;

/// <summary>
/// A question written by hand with its known answer (07 §2): eval runs ask it and check the result.
/// Its key ("nw-001") stays when the golden file is imported again, so runs stay comparable.
/// </summary>
public sealed class GoldenQuestion : Entity, ITenantOwned
{
    public Guid TenantId { get; private set; }
    public string Key { get; private set; } = null!;
    public string Question { get; private set; } = null!;
    public GoldenCategory Category { get; private set; }
    public string ExpectedAnswer { get; private set; } = null!;
    public Guid? ExpectedDocumentId { get; private set; }
    public IReadOnlyList<int> ExpectedPages { get; private set; } = [];
    public IReadOnlyList<string> MustContain { get; private set; } = [];
    public IReadOnlyList<string> MustNotContain { get; private set; } = [];

    private GoldenQuestion() { } // used by EF Core

    public static GoldenQuestion Create(Guid tenantId, string key, GoldenEntry entry)
    {
        if (tenantId == Guid.Empty)
            throw new ArgumentException("Tenant is required.", nameof(tenantId));
        ArgumentException.ThrowIfNullOrWhiteSpace(key);

        var question = new GoldenQuestion { TenantId = tenantId, Key = key.Trim() };
        question.Change(entry);
        return question;
    }

    /// <summary>Takes what the golden file says now.</summary>
    /// <returns>False when nothing changed.</returns>
    public bool Change(GoldenEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        var problems = entry.FindProblems();
        if (problems.Count > 0)
            throw new DomainException($"Golden question {Key}: {string.Join(" ", problems)}");

        // Pages in order and once each: [12, 11, 12] and [11, 12] mean the same place.
        var pages = entry.ExpectedPages.Distinct().Order().ToList();
        var changed =
            Question != entry.Question.Trim()
            || Category != entry.Category
            || ExpectedAnswer != entry.ExpectedAnswer.Trim()
            || ExpectedDocumentId != entry.ExpectedDocumentId
            || !ExpectedPages.SequenceEqual(pages)
            || !MustContain.SequenceEqual(entry.MustContain)
            || !MustNotContain.SequenceEqual(entry.MustNotContain);

        Question = entry.Question.Trim();
        Category = entry.Category;
        ExpectedAnswer = entry.ExpectedAnswer.Trim();
        ExpectedDocumentId = entry.ExpectedDocumentId;
        ExpectedPages = pages;
        MustContain = [.. entry.MustContain];
        MustNotContain = [.. entry.MustNotContain];
        return changed;
    }
}
