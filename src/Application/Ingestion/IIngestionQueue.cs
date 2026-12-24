namespace TenantRag.Application.Ingestion;

/// <summary>Hands work to the Worker. Returns at once; the work happens in the background.</summary>
public interface IIngestionQueue
{
    void Enqueue(Guid tenantId, Guid documentId);

    /// <summary>Removes a deleted document's file from storage, with retries (02 §6).</summary>
    void EnqueueFileDeletion(string storageKey);
}
