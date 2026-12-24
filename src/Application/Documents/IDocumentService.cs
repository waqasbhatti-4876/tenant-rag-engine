using TenantRag.Domain.Documents;

namespace TenantRag.Application.Documents;

public interface IDocumentService
{
    Task<UploadResult> UploadAsync(UploadRequest request, CancellationToken cancellationToken);

    Task<DocumentPage> ListAsync(
        DocumentStatus? status,
        int page,
        int pageSize,
        CancellationToken cancellationToken
    );

    /// <summary>A Failed document gets a fresh start: back to Uploaded, attempts reset, job enqueued again.</summary>
    Task<RetryOutcome> RetryAsync(Guid documentId, CancellationToken cancellationToken);

    /// <summary>
    /// Deletes the document and its chunks at once; answers that cited it stay, with "source
    /// removed". The file is deleted in the background. False when there is no such document.
    /// </summary>
    Task<bool> DeleteAsync(Guid documentId, CancellationToken cancellationToken);

    /// <summary>The original PDF, for the viewer (05 §4). Null when the tenant has no such document.</summary>
    Task<DocumentFile?> OpenFileAsync(Guid documentId, CancellationToken cancellationToken);
}

/// <param name="Content">The whole file (max 50 MB), seekable. The caller disposes it.</param>
public sealed record DocumentFile(Stream Content, string FileName);

/// <param name="OpenContent">Opens the uploaded file; may be called more than once (hash first, then store).</param>
public sealed record UploadRequest(
    Guid UploadedBy,
    string FileName,
    long SizeBytes,
    Func<Stream> OpenContent
);

public enum UploadOutcome
{
    Accepted,
    TooLarge,
    NotAPdf,
    Duplicate,
}

public enum RetryOutcome
{
    Accepted,
    NotFound,
    NotFailed,
}

public sealed record UploadResult(
    UploadOutcome Outcome,
    Guid? DocumentId = null,
    Guid? ExistingDocumentId = null
);

public sealed record DocumentSummary(
    Guid Id,
    string FileName,
    DocumentStatus Status,
    int? PageCount,
    long SizeBytes,
    string? Error,
    DateTimeOffset CreatedAt,
    DateTimeOffset? ReadyAt
);

public sealed record DocumentPage(IReadOnlyList<DocumentSummary> Items, int Total);
