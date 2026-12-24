using Hangfire;
using TenantRag.Application.Ingestion;

namespace TenantRag.Infrastructure.Ingestion;

/// <summary>Stores the job in Postgres (hangfire schema); the Worker picks it up.</summary>
public sealed class HangfireIngestionQueue(IBackgroundJobClient jobs) : IIngestionQueue
{
    // Hangfire swaps CancellationToken.None for the Worker's shutdown token when the job runs
    public void Enqueue(Guid tenantId, Guid documentId) =>
        jobs.Enqueue<IngestDocumentJob>(job =>
            job.RunAsync(tenantId, documentId, CancellationToken.None)
        );

    public void EnqueueFileDeletion(string storageKey) =>
        jobs.Enqueue<DeleteDocumentFileJob>(job =>
            job.RunAsync(storageKey, CancellationToken.None)
        );
}
