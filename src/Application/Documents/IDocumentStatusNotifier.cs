using TenantRag.Domain.Documents;

namespace TenantRag.Application.Documents;

/// <summary>
/// A document moved to a new status. <paramref name="Progress"/> (0-1) is set while embedding
/// and when Ready, null otherwise (03-ingestion-pipeline.md §6).
/// </summary>
public sealed record DocumentStatusChanged(
    Guid TenantId,
    Guid DocumentId,
    DocumentStatus Status,
    double? Progress,
    string? Error
);

/// <summary>
/// Announces a status change to every Api instance, whichever process it happened in (Api or Worker).
/// Best effort: a lost event must never fail an upload or an ingestion job.
/// </summary>
public interface IDocumentStatusNotifier
{
    Task NotifyAsync(DocumentStatusChanged change, CancellationToken cancellationToken);
}
