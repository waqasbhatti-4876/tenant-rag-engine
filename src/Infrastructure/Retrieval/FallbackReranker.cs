using Microsoft.Extensions.Logging;
using TenantRag.Application.Retrieval;

namespace TenantRag.Infrastructure.Retrieval;

/// <summary>
/// The parser service is now on the question path (ADR-003). If it is down or too slow, the question
/// still gets an answer, from hybrid search's order, instead of an error.
/// </summary>
public sealed class FallbackReranker(IReranker primary, ILogger<FallbackReranker> logger)
    : IReranker
{
    private static readonly NoOpReranker HybridOrder = new();

    public async Task<IReadOnlyList<double>> ScoreAsync(
        string query,
        IReadOnlyList<string> passages,
        CancellationToken cancellationToken
    )
    {
        try
        {
            return await primary.ScoreAsync(query, passages, cancellationToken);
        }
        // Down, error status, or our timeout. NOT when the caller cancelled (the user pressed Stop).
        catch (Exception ex)
            when (ex is HttpRequestException
                || (ex is TaskCanceledException && !cancellationToken.IsCancellationRequested)
            )
        {
            logger.LogWarning(
                ex,
                "Reranker unavailable, keeping hybrid search for {PassageCount} passages",
                passages.Count
            );
            return await HybridOrder.ScoreAsync(query, passages, cancellationToken);
        }
    }
}
