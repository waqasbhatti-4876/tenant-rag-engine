using TenantRag.Domain.Common;

namespace TenantRag.Domain.Documents;

public sealed class Document : Entity, ITenantOwned
{
    public Guid TenantId { get; private set; }
    public Guid UploadedBy { get; private set; }
    public string FileName { get; private set; } = null!;
    public string StorageKey { get; private set; } = null!;
    public string Sha256 { get; private set; } = null!;
    public long SizeBytes { get; private set; }
    public int? PageCount { get; private set; }
    public DocumentStatus Status { get; private set; }
    public string? Error { get; private set; }
    public int Attempts { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset? ReadyAt { get; private set; }

    private Document() { } // used by EF Core

    public static Document Create(
        Guid tenantId,
        Guid uploadedBy,
        string fileName,
        string sha256,
        long sizeBytes,
        DateTimeOffset now
    )
    {
        if (tenantId == Guid.Empty)
            throw new ArgumentException("Tenant is required.", nameof(tenantId));
        if (uploadedBy == Guid.Empty)
            throw new ArgumentException("Uploader is required.", nameof(uploadedBy));
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);
        ArgumentException.ThrowIfNullOrWhiteSpace(sha256);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(sizeBytes);

        var document = new Document
        {
            TenantId = tenantId,
            UploadedBy = uploadedBy,
            FileName = fileName.Trim(),
            Sha256 = sha256.ToLowerInvariant(),
            SizeBytes = sizeBytes,
            Status = DocumentStatus.Uploaded,
            CreatedAt = now,
        };
        document.StorageKey = $"tenants/{tenantId}/documents/{document.Id}.pdf";
        return document;
    }

    // ---- Status state machine (03-ingestion-pipeline.md §2) ----

    /// <summary>Job starts (or restarts after a crash/automatic retry). Not allowed once Ready.</summary>
    public void StartParsing()
    {
        EnsureStatus(
            DocumentStatus.Parsing,
            DocumentStatus.Uploaded,
            DocumentStatus.Parsing,
            DocumentStatus.Chunking,
            DocumentStatus.Embedding,
            DocumentStatus.Failed
        );
        Status = DocumentStatus.Parsing;
        Attempts++;
        Error = null;
    }

    public void StartChunking(int pageCount)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(pageCount);
        EnsureStatus(DocumentStatus.Chunking, DocumentStatus.Parsing);
        Status = DocumentStatus.Chunking;
        PageCount = pageCount;
    }

    public void StartEmbedding()
    {
        EnsureStatus(DocumentStatus.Embedding, DocumentStatus.Chunking);
        Status = DocumentStatus.Embedding;
    }

    public void MarkReady(DateTimeOffset now)
    {
        EnsureStatus(DocumentStatus.Ready, DocumentStatus.Embedding);
        Status = DocumentStatus.Ready;
        ReadyAt = now;
    }

    public void MarkFailed(string error)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(error);
        EnsureStatus(
            DocumentStatus.Failed,
            DocumentStatus.Uploaded,
            DocumentStatus.Parsing,
            DocumentStatus.Chunking,
            DocumentStatus.Embedding,
            DocumentStatus.Failed
        );
        Status = DocumentStatus.Failed;
        Error = error;
    }

    /// <summary>User clicks "Retry" on a failed document: start over with a fresh attempt counter.</summary>
    public void ResetForRetry()
    {
        EnsureStatus(DocumentStatus.Uploaded, DocumentStatus.Failed);
        Status = DocumentStatus.Uploaded;
        Attempts = 0;
        Error = null;
    }

    private void EnsureStatus(DocumentStatus target, params DocumentStatus[] allowedFrom)
    {
        if (!allowedFrom.Contains(Status))
        {
            throw new DomainException($"Document {Id} cannot move from {Status} to {target}.");
        }
    }
}
