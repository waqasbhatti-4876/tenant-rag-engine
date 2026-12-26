namespace TenantRag.Domain.Evals;

/// <summary>
/// What the judge said about one answer (07 §4.2), on a scale from 1 (worst) to 5 (best).
/// </summary>
/// <param name="Faithfulness">Is every claim supported by the sources?</param>
/// <param name="Relevance">Does it answer what was asked, as far as the sources allow?</param>
/// <param name="UnsupportedClaims">The claims without support in the sources, in the judge's words.</param>
/// <param name="Reason">One or two sentences: why these scores.</param>
public sealed record JudgeVerdict(
    int Faithfulness,
    int Relevance,
    IReadOnlyList<string> UnsupportedClaims,
    string Reason
)
{
    public static bool IsScore(int score) => score is >= 1 and <= 5;
}
