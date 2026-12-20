namespace TenantRag.Domain.Usage;

/// <summary>Why a model was called (02-data-model.md, llm_calls.purpose). Used to split costs.</summary>
public enum LlmPurpose
{
    Rewrite,
    Route,
    Answer,
    Judge,
    EmbedQuery,
    EmbedIngest,
    RerankLlm,
}
