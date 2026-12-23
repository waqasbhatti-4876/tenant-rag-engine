using TenantRag.Application.Ingestion;

namespace TenantRag.Api.IntegrationTests.Fakes;

/// <summary>Every text gets the same vector, so a chunk stored with <see cref="Vector"/> is the closest match.</summary>
public sealed class FixedEmbeddings : IEmbeddingService
{
    /// <summary>text-embedding-3-small: the size of the chunks.embedding column.</summary>
    public const int Dimensions = 1536;

    public static float[] Vector
    {
        get
        {
            var vector = new float[Dimensions];
            vector[0] = 1;
            return vector;
        }
    }
    public string Model => "fake-embedding";

    public Task<EmbeddingBatch> EmbedAsync(
        IReadOnlyList<string> texts,
        CancellationToken cancellationToken
    )
    {
        return Task.FromResult(new EmbeddingBatch([.. texts.Select(_ => Vector)], 5, 0.0001m));
    }
}
