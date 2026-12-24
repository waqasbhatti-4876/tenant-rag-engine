using System.Collections.Concurrent;
using TenantRag.Application.Ingestion;

namespace TenantRag.Api.IntegrationTests.Fakes;

/// <summary>Stands in for Hangfire in Api tests: remembers what was enqueued, runs nothing.</summary>
public sealed class RecordingIngestionQueue : IIngestionQueue
{
    public ConcurrentQueue<(Guid TenantId, Guid DocumentId)> Jobs { get; } = new();

    public ConcurrentQueue<string> FileDeletions { get; } = new();

    public void Enqueue(Guid tenantId, Guid documentId) => Jobs.Enqueue((tenantId, documentId));

    public void EnqueueFileDeletion(string storageKey) => FileDeletions.Enqueue(storageKey);
}
