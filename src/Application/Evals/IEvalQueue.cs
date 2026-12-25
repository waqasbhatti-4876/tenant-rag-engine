using TenantRag.Application.Retrieval;
using TenantRag.Domain.Evals;

namespace TenantRag.Application.Evals;

/// <summary>Hands a queued run to the eval job, which runs in the background.</summary>
public interface IEvalQueue
{
    void Enqueue(Guid tenantId, Guid runId);
}

/// <summary>The rerankers a run can choose from.</summary>
public interface IEvalRerankers
{
    /// <summary>
    /// The reranker for this choice, without the chat's fallback: a run must measure what it says it
    /// measures. Null when it is switched off in this process (Reranker:Mode None).
    /// </summary>
    IReranker? Get(EvalReranker choice);
}
