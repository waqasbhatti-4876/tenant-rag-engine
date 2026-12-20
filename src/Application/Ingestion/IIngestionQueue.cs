namespace TenantRag.Application.Ingestion;

/// <summary>Hands a document to the Worker. Returns at once; the work happens in the background.</summary>
public interface IIngestionQueue
{
    void Enqueue(Guid tenantId, Guid documentId);
}
