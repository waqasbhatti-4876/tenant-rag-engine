using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;
using TenantRag.Application.Ingestion;
using TenantRag.Application.Keys;
using TenantRag.Domain.Tenants;
using TenantRag.Infrastructure.Persistence.Configurations;

namespace TenantRag.Infrastructure.Ingestion;

/// <summary>
/// POST /v1/embeddings. Rate limits (429) and server errors are retried by the resilience
/// handler registered with this HttpClient (DependencyInjection.AddIngestionPipeline).
/// </summary>
public sealed class OpenAiEmbeddingService(
    HttpClient http,
    IAiKeys keys,
    IOptions<OpenAiOptions> options
) : IEmbeddingService
{
    private readonly OpenAiOptions _options = options.Value;
    public string Model => _options.EmbeddingModel;

    public async Task<EmbeddingBatch> EmbedAsync(
        IReadOnlyList<string> texts,
        CancellationToken cancellationToken
    )
    {
        if (texts.Count == 0)
            return new EmbeddingBatch([], 0, 0m);

        var key = await keys.GetAsync(AiProvider.OpenAi, cancellationToken);
        using var request = new HttpRequestMessage(HttpMethod.Post, "embeddings")
        {
            Content = JsonContent.Create(new EmbeddingRequest(Model, texts)),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key.Value);

        using var response = await http.SendAsync(request, cancellationToken);
        if (response.StatusCode == HttpStatusCode.Unauthorized)
            throw AiKeyException.Rejected(AiProvider.OpenAi, key.IsOwn, inner: null);
        response.EnsureSuccessStatusCode();

        var body = await response.Content.ReadFromJsonAsync<EmbeddingResponse>(cancellationToken)
            ?? throw new InvalidOperationException("OpenAI returned an empty response.");

        // "index" says which input each vector belongs to; don't rely on the order of the list.
        var vectors = body.Data.OrderBy(d => d.Index).Select(d => d.Embedding).ToList();
        if (vectors.Count != texts.Count)
            throw new InvalidOperationException(
                $"OpenAI returned {vectors.Count} vectors for {texts.Count} texts."
            );
        if (vectors.Any(v => v.Length != ChunkConfiguration.EmbeddingDimensions))
            throw new InvalidOperationException(
                $"Expected vectors of {ChunkConfiguration.EmbeddingDimensions} numbers from {Model}."
            );

        var tokens = body.Usage.PromptTokens;
        var cost = tokens * _options.EmbeddingPricePerMillionTokens / 1_000_000m;
        return new EmbeddingBatch(vectors, tokens, cost, key.IsOwn);
    }

    private sealed record EmbeddingRequest(
        [property: JsonPropertyName("model")] string Model,
        [property: JsonPropertyName("input")] IReadOnlyList<string> Input
    );

    private sealed record EmbeddingResponse(
        [property: JsonPropertyName("data")] List<EmbeddingData> Data,
        [property: JsonPropertyName("usage")] EmbeddingUsage Usage
    );

    private sealed record EmbeddingData(
        [property: JsonPropertyName("index")] int Index,
        [property: JsonPropertyName("embedding")] float[] Embedding
    );

    private sealed record EmbeddingUsage(
        [property: JsonPropertyName("prompt_tokens")] int PromptTokens
    );
}
