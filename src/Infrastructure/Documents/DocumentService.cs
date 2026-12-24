using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Npgsql;
using TenantRag.Application.Documents;
using TenantRag.Application.Ingestion;
using TenantRag.Application.Tenancy;
using TenantRag.Domain.Documents;
using TenantRag.Infrastructure.Persistence;

namespace TenantRag.Infrastructure.Documents;

public sealed class DocumentService(
    AppDbContext db,
    ITenantContext tenantContext,
    IDocumentStorage storage,
    IIngestionQueue ingestionQueue,
    IDocumentStatusNotifier statusNotifier,
    TimeProvider timeProvider,
    ILogger<DocumentService> logger
) : IDocumentService
{
    // 03-ingestion-pipeline.md
    public const long MaxSizeBytes = 50L * 1024 * 1024;
    private static readonly byte[] PdfSignature = "%PDF-"u8.ToArray();

    public async Task<UploadResult> UploadAsync(
        UploadRequest request,
        CancellationToken cancellationToken
    )
    {
        var tenantId = tenantContext.TenantId
            ?? throw new InvalidOperationException("Uploading needs a tenant.");

        // 1. Cheap checks first: size, then the first bytes (never trust the file name or Content-Type).
        if (request.SizeBytes > MaxSizeBytes)
            return new UploadResult(UploadOutcome.TooLarge);

        string sha256;
        await using (var content = request.OpenContent())
        {
            if (!await StartsWithPdfSignatureAsync(content, cancellationToken))
                return new UploadResult(UploadOutcome.NotAPdf);

            content.Position = 0;
            sha256 = Convert.ToHexStringLower(
                await SHA256.HashDataAsync(content, cancellationToken)
            );
        }

        // 2. Same file already uploaded by this tenant? (Tenant-filtered: other tenants' files don't count.)
        var existingId = await FindBySha256Async(sha256, cancellationToken);
        if (existingId is not null)
            return new UploadResult(UploadOutcome.Duplicate, ExistingDocumentId: existingId);

        // 3. Store the file, then the row. If the row fails, remove the file so nothing is orphaned.
        var document = Document.Create(
            tenantId,
            request.UploadedBy,
            Path.GetFileName(request.FileName),
            sha256,
            request.SizeBytes,
            timeProvider.GetUtcNow()
        );

        await using (var content = request.OpenContent())
        {
            await storage.SaveAsync(document.StorageKey, content, cancellationToken);
        }

        try
        {
            db.Documents.Add(document);
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex)
            when (ex.InnerException
                    is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation }
            )
        {
            // Two identical uploads at the same moment: the unique index (tenant_id, sha256) caught the second one.
            await storage.DeleteAsync(document.StorageKey, CancellationToken.None);
            return new UploadResult(
                UploadOutcome.Duplicate,
                ExistingDocumentId: await FindBySha256Async(sha256, cancellationToken)
            );
        }

        // 4. Hand it to the Worker: parse, chunk, embed happen in the background.
        ingestionQueue.Enqueue(tenantId, document.Id);

        await NotifyAsync(document, cancellationToken);

        logger.LogInformation(
            "Document {DocumentId} upload ({SizeBytes})",
            document.Id,
            document.SizeBytes
        );
        return new UploadResult(UploadOutcome.Accepted, DocumentId: document.Id);
    }

    public async Task<DocumentPage> ListAsync(
        DocumentStatus? status,
        int page,
        int pageSize,
        CancellationToken cancellationToken
    )
    {
        var query = db.Documents.AsNoTracking();
        if (status is not null)
            query = query.Where(d => d.Status == status);

        var total = await query.CountAsync(cancellationToken);
        var items = await query
            .OrderByDescending(d => d.CreatedAt)
            .ThenByDescending(d => d.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(d => new DocumentSummary(
                d.Id,
                d.FileName,
                d.Status,
                d.PageCount,
                d.SizeBytes,
                d.Error,
                d.CreatedAt,
                d.ReadyAt
            ))
            .ToListAsync(cancellationToken);

        return new DocumentPage(items, total);
    }

    public async Task<RetryOutcome> RetryAsync(Guid documentId, CancellationToken cancellationToken)
    {
        // Tenant-filtered: another tenant's document is simply "not found" (05-api-contracts.md §1).
        var document = await db.Documents.FirstOrDefaultAsync(
            d => d.Id == documentId,
            cancellationToken
        );
        if (document is null)
            return RetryOutcome.NotFound;
        if (document.Status != DocumentStatus.Failed)
            return RetryOutcome.NotFailed;

        document.ResetForRetry();
        await db.SaveChangesAsync(cancellationToken);
        ingestionQueue.Enqueue(document.TenantId, document.Id);
        await NotifyAsync(document, cancellationToken);

        logger.LogInformation("Document {DocumentId} queued again after a failure.", document.Id);
        return RetryOutcome.Accepted;
    }

    public async Task<bool> DeleteAsync(Guid documentId, CancellationToken cancellationToken)
    {
        // Tenant-filtered, as in RetryAsync: another tenant's document is "not found".
        var document = await db.Documents.FirstOrDefaultAsync(
            d => d.Id == documentId,
            cancellationToken
        );
        if (document is null)
            return false;

        // The database first: chunks go with the row (ON DELETE CASCADE), so the document leaves
        // search at once. The file goes after, in the Worker: a storage hiccup must not fail this.
        db.Documents.Remove(document);
        await db.SaveChangesAsync(cancellationToken);
        ingestionQueue.EnqueueFileDeletion(document.StorageKey);

        logger.LogInformation("Document {DocumentId} deleted.", document.Id);
        return true;
    }

    public async Task<DocumentFile?> OpenFileAsync(
        Guid documentId,
        CancellationToken cancellationToken
    )
    {
        // Tenant-filtered: another tenant's document is "not found", and its file is never read.
        var document = await db
            .Documents.Where(d => d.Id == documentId)
            .Select(d => new { d.StorageKey, d.FileName })
            .FirstOrDefaultAsync(cancellationToken);
        if (document is null)
            return null;

        var content = await storage.OpenReadAsync(document.StorageKey, cancellationToken);
        return new DocumentFile(content, document.FileName);
    }

    /// <summary>Other open tabs of this tenant see the new or retried document at once.</summary>
    private Task NotifyAsync(Document document, CancellationToken cancellationToken) =>
        statusNotifier.NotifyAsync(
            new DocumentStatusChanged(
                document.TenantId,
                document.Id,
                document.Status,
                Progress: null,
                document.Error
            ),
            cancellationToken
        );

    private Task<Guid?> FindBySha256Async(string sha256, CancellationToken cancellationToken) =>
        db
            .Documents.Where(d => d.Sha256 == sha256)
            .Select(d => (Guid?)d.Id)
            .FirstOrDefaultAsync(cancellationToken);

    private static async Task<bool> StartsWithPdfSignatureAsync(
        Stream content,
        CancellationToken cancellationToken
    )
    {
        var header = new byte[PdfSignature.Length];
        var read = await content.ReadAtLeastAsync(
            header,
            header.Length,
            throwOnEndOfStream: false,
            cancellationToken
        );
        return read == header.Length && header.AsSpan().SequenceEqual(PdfSignature);
    }
}
