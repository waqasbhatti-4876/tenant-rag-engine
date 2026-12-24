using Hangfire;
using Microsoft.Extensions.Logging;
using TenantRag.Application.Documents;

namespace TenantRag.Infrastructure.Ingestion;

/// <summary>
/// Removes a deleted document's PDF from storage (02 §6). Runs in the Worker. Safe to run again:
/// deleting a file that is already gone succeeds.
/// </summary>
public sealed class DeleteDocumentFileJob(
    IDocumentStorage storage,
    ILogger<DeleteDocumentFileJob> logger
)
{
    // Storage briefly down: try again after 1, 5 and 15 minutes, like ingestion (03 §5).
    [AutomaticRetry(Attempts = 3, DelaysInSeconds = [60, 300, 900])]
    public async Task RunAsync(string storageKey, CancellationToken cancellationToken)
    {
        await storage.DeleteAsync(storageKey, cancellationToken);
        logger.LogInformation("Deleted file {StorageKey}", storageKey);
    }
}
