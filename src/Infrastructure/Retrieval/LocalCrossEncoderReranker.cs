using System.Net.Http.Json;
using TenantRag.Application.Retrieval;

namespace TenantRag.Infrastructure.Retrieval;

/// <summary>Calls the cross-encoder in the Python parser service: POST /rerank (ADR-003).</summary>
public sealed class LocalCrossEncoderReranker(HttpClient http) : IReranker
{
    public async Task<IReadOnlyList<double>> ScoreAsync(
        string query,
        IReadOnlyList<string> passages,
        CancellationToken cancellationToken
    )
    {
        if (passages.Count == 0)
            return [];

        using var response = await http.PostAsJsonAsync(
            "rerank",
            new RerankRequest(query, passages),
            cancellationToken
        );
        response.EnsureSuccessStatusCode();

        var result = await response.Content.ReadFromJsonAsync<RerankResponse>(cancellationToken)
            ?? throw new InvalidOperationException("The reranker returned an empty response.");
        return result.Scores;
    }

    // The JSON of services/parser/app/models.py (PostAsJsonAsync writes camelCase).
    private sealed record RerankRequest(string Query, IReadOnlyList<string> Passages);

    private sealed record RerankResponse(List<double> Scores);
}
