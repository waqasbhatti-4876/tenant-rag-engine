using Microsoft.Extensions.DependencyInjection;
using TenantRag.Application.Evals;
using TenantRag.Application.Retrieval;
using TenantRag.Domain.Evals;
using TenantRag.Infrastructure.Retrieval;

namespace TenantRag.Infrastructure.Evals;

/// <summary>
/// The cross-encoder without the chat's fallback: if the parser does not answer, the question fails
/// with an error instead of quietly measuring hybrid search's order.
/// </summary>
public sealed class EvalRerankers(IServiceProvider services) : IEvalRerankers
{
    public IReranker? Get(EvalReranker choice) =>
        choice switch
        {
            EvalReranker.None => new NoOpReranker(),
            // Registered by AddReranker unless Reranker:Mode is None.
            _ => services.GetService<LocalCrossEncoderReranker>(),
        };
}
