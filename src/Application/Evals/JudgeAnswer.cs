namespace TenantRag.Application.Evals;

/// <summary>
/// The JSON the model must return for prompt judge.v1. The schema is generated from this class, so it
/// needs settable properties. The rest of the app uses the checked <see cref="Domain.Evals.JudgeVerdict"/>.
/// </summary>
public sealed class JudgeAnswer
{
    // The claims and the reason first: the model looks at the evidence before it scores.
    public List<string> UnsupportedClaims { get; set; } = [];
    public string Reason { get; set; } = "";
    public int Faithfulness { get; set; }
    public int Relevance { get; set; }
}
