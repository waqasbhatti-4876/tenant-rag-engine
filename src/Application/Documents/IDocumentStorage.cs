namespace TenantRag.Application.Documents;

/// <summary>Where the original PDF files live (RustFS locally, S3 in AWS).</summary>
public interface IDocumentStorage
{
    Task SaveAsync(string key, Stream content, CancellationToken cancellationToken);

    /// <summary>The whole file, in memory (max 50 MB). The caller disposes the stream.</summary>
    Task<Stream> OpenReadAsync(string key, CancellationToken cancellationToken);

    Task DeleteAsync(string key, CancellationToken cancellationToken);

    /// <summary>For /health/ready: can we reach the bucket?</summary>
    Task<bool> IsAvailableAsync(CancellationToken cancellationToken);
}
