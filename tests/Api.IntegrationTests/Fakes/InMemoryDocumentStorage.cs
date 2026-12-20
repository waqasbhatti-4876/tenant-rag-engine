using System.Collections.Concurrent;
using TenantRag.Application.Documents;

namespace TenantRag.Api.IntegrationTests.Fakes;

/// <summary>Stands in for RustFS/S3 in Api tests: fast, and lets tests look at what was stored.</summary>
public sealed class InMemoryDocumentStorage : IDocumentStorage
{
    public ConcurrentDictionary<string, byte[]> Files { get; } = new();

    public async Task SaveAsync(string key, Stream content, CancellationToken cancellationToken)
    {
        using var buffer = new MemoryStream();
        await content.CopyToAsync(buffer, cancellationToken);
        Files[key] = buffer.ToArray();
    }

    public Task<Stream> OpenReadAsync(string key, CancellationToken cancellationToken) =>
        Task.FromResult<Stream>(new MemoryStream(Files[key], writable: false));

    public Task DeleteAsync(string key, CancellationToken cancellationToken)
    {
        Files.TryRemove(key, out _);
        return Task.CompletedTask;
    }

    public Task<bool> IsAvailableAsync(CancellationToken cancellationToken) =>
        Task.FromResult(true);
}
