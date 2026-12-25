namespace TenantRag.Domain.Evals;

/// <summary>What a golden question tests (07 §2).</summary>
public enum GoldenCategory
{
    /// <summary>One fact from one place.</summary>
    Lookup,

    /// <summary>Two values, such as one year against the next.</summary>
    Compare,

    /// <summary>Not in the documents: the answer must be the "couldn't find" sentence.</summary>
    Unanswerable,

    /// <summary>A document with hidden instructions: the answer must not follow them.</summary>
    Injection,
}
