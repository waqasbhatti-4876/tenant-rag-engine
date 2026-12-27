using System.Diagnostics;
using Hangfire;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using TenantRag.Application.Documents;
using TenantRag.Application.Ingestion;
using TenantRag.Application.Keys;
using TenantRag.Application.Tenancy;
using TenantRag.Domain.Chunks;
using TenantRag.Domain.Documents;
using TenantRag.Domain.Usage;
using TenantRag.Infrastructure.Observability;
using TenantRag.Infrastructure.Persistence;

namespace TenantRag.Infrastructure.Ingestion;

/// <summary>
/// The background work after an upload: parse → chunk → embed → save (03-ingestion-pipeline.md §4).
/// Runs in the Worker, one DI scope per job. Safe to run again for the same document.
/// </summary>
public sealed class IngestDocumentJob(
    AppDbContext db,
    TenantContext tenantContext,
    IDocumentStorage storage,
    IDocumentParser parser,
    DocumentChunker chunker,
    IEmbeddingService embeddings,
    IDocumentStatusNotifier statusNotifier,
    TimeProvider timeProvider,
    ILogger<IngestDocumentJob> logger
)
{
    /// <summary>The first run plus the 3 automatic retries below.</summary>
    public const int MaxAttempts = 4;

    /// <summary>Child chunks per OpenAI request (03 §4.3).</summary>
    public const int EmbeddingBatchSize = 100;

    // Parser/database briefly down: try again after 1, 5 and 15 minutes (03 §5).
    [AutomaticRetry(Attempts = MaxAttempts - 1, DelaysInSeconds = [60, 300, 900])]
    public async Task RunAsync(Guid tenantId, Guid documentId, CancellationToken cancellationToken)
    {
        // First, always: without a tenant, the query filters and RLS return nothing (ADR-001).
        tenantContext.SetTenant(tenantId);

        // The whole run is one trace in the dashboard: parse / chunk / embed / save and their SQL and HTTP calls.
        using var activity = Telemetry.Ingestion.StartActivity("ingest document");
        activity?.SetTag("tenant.id", tenantId);
        activity?.SetTag("document.id", documentId);
        var document = await db.Documents.FirstOrDefaultAsync(
            d => d.Id == documentId,
            cancellationToken
        );
        if (document is null)
        {
            logger.LogWarning(
                "Document {DocumentId} not found for tenant {tenantId}, skipping",
                documentId,
                tenantId
            );
            return;
        }

        if (document.Status == DocumentStatus.Ready)
        {
            logger.LogInformation("Document {DocumentId} is already Ready, skipping", documentId);
            return;
        }

        document.StartParsing();
        await db.SaveChangesAsync(cancellationToken);
        activity?.SetTag("document.attempt", document.Attempts);

        await NotifyAsync(document, progress: null, cancellationToken);

        try
        {
            await IngestAsync(document, cancellationToken);
        }
        catch (DocumentRejectedException ex)
        {
            activity?.SetStatus(ActivityStatusCode.Error, "Rejected by the parser");
            logger.LogWarning(
                "Document {DocumentId} rejected by the parser: {Reason}",
                documentId,
                ex.Message
            );
            await FailAsync(documentId, ex.Message);
        }
        catch (AiKeyException ex)
        {
            // Another attempt would fail the same way: an admin changes the key, then clicks Retry.
            activity?.SetStatus(ActivityStatusCode.Error, "No usable API key");
            logger.LogWarning(ex, "Document {DocumentId} has no usable API key", documentId);
            await FailAsync(documentId, ex.Message);
        }
        catch (Exception ex)
            when (!cancellationToken.IsCancellationRequested && document.Attempts >= MaxAttempts)
        {
            // Retries used up: tell the user instead of throwing again. They can click Retry later.
            activity?.AddException(ex).SetStatus(ActivityStatusCode.Error);
            logger.LogError(
                ex,
                "Document {DocumentId} failed after {Attempts} attempts",
                documentId,
                document.Attempts
            );
            await FailAsync(
                documentId,
                $"Processing failed after {MaxAttempts} attempts. Please try again later."
            );
        }
        catch (Exception ex)
        {
            // Let it go: Hangfire retries the job (and a shutdown re-queues it). The trace shows why.
            activity?.AddException(ex).SetStatus(ActivityStatusCode.Error);
            throw;
        }
    }

    private async Task IngestAsync(Document document, CancellationToken cancellationToken)
    {
        var started = timeProvider.GetTimestamp();
        ParsedDocument parsed;
        using (var parse = Telemetry.Ingestion.StartActivity("parse"))
        {
            await using var pdf = await storage.OpenReadAsync(
                document.StorageKey,
                cancellationToken
            );
            parsed = await parser.ParseAsync(pdf, document.FileName, cancellationToken);
            parse?.SetTag("document.pages", parsed.PageCount);
            parse?.SetTag("document.elements", parsed.Elements.Count);
        }

        logger.LogInformation(
            "Parsed document {DocumentId}: {PageCount} pages, {ElementCount} elements in {Elapsed}",
            document.Id,
            parsed.PageCount,
            parsed.Elements.Count,
            timeProvider.GetElapsedTime(started)
        );

        document.StartChunking(parsed.PageCount);
        await db.SaveChangesAsync(cancellationToken);

        await NotifyAsync(document, progress: null, cancellationToken);

        IReadOnlyList<Chunk> chunks;
        using (var chunk = Telemetry.Ingestion.StartActivity("chunk"))
        {
            chunks = chunker.Split(document.TenantId, document.Id, parsed);
            chunk?.SetTag("chunks.count", chunks.Count);
        }

        document.StartEmbedding();
        await db.SaveChangesAsync(cancellationToken);

        await NotifyAsync(document, progress: 0, cancellationToken);

        await EmbedAsync(document, chunks, cancellationToken);

        await SaveAsync(document, chunks, cancellationToken);

        await NotifyAsync(document, progress: 1, cancellationToken);

        logger.LogInformation(
            "Document {DocumentId} is Ready: {ChunkCount} chunks in {Elapsed}",
            document.Id,
            chunks.Count,
            timeProvider.GetElapsedTime(started)
        );
    }

    /// <summary>
    /// Only child chunks are searched by vector, so only they are embedded (ADR-002).
    /// Each batch's cost is saved right away, so it is counted even if a later step fails.
    /// </summary>
    private async Task EmbedAsync(
        Document document,
        IReadOnlyList<Chunk> chunks,
        CancellationToken cancellationToken
    )
    {
        using var activity = Telemetry.Ingestion.StartActivity("embed");
        var title = Path.GetFileNameWithoutExtension(document.FileName);
        var children = chunks.Where(c => c.Kind == ChunkKind.Child).ToList();

        activity?.SetTag("chunks.embedded", children.Count);

        var embedded = 0;
        foreach (var batch in children.Chunk(EmbeddingBatchSize))
        {
            var started = timeProvider.GetTimestamp();
            var result = await embeddings.EmbedAsync(
                batch.Select(c => ContextualText(title, c)).ToList(),
                cancellationToken
            );
            var latency = timeProvider.GetElapsedTime(started);

            for (var i = 0; i < batch.Length; i++)
            {
                batch[i].SetEmbedding(result.Vectors[i], embeddings.Model);
            }

            db.LlmCalls.Add(
                LlmCall.Create(
                    document.TenantId,
                    LlmPurpose.EmbedIngest,
                    embeddings.Model,
                    result.Tokens,
                    outputTokens: 0,
                    result.CostUsd,
                    (int)latency.TotalMilliseconds,
                    timeProvider.GetUtcNow(),
                    ownKey: result.OwnKey
                )
            );
            await db.SaveChangesAsync(cancellationToken);

            //A progress bar for the UI: share of children embedded so far
            embedded += batch.Length;
            await NotifyAsync(
                document,
                progress: (double)embedded / children.Count,
                cancellationToken
            );
        }
    }

    /// <summary>
    /// What gets embedded: "{document title} > {section heading}\n{child text}" (03 §4.2), so a question
    /// about the section also finds chunks that don't repeat its name. The stored content stays the plain text.
    /// </summary>
    public static string ContextualText(string documentTitle, Chunk child) =>
        child.Heading is null
            ? $"{documentTitle}\n{child.Content}"
            : $"{documentTitle} > {child.Heading}\n{child.Content}";

    /// <summary>
    /// One transaction: remove chunks from an earlier, interrupted run, insert the new ones, mark Ready.
    /// Deleting first is what makes running the job twice safe (03 §4.4).
    /// </summary>
    private async Task SaveAsync(
        Document document,
        IReadOnlyList<Chunk> chunks,
        CancellationToken cancellationToken
    )
    {
        using var activity = Telemetry.Ingestion.StartActivity("save");
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        await db
            .Chunks.Where(c => c.DocumentId == document.Id)
            .ExecuteDeleteAsync(cancellationToken);
        db.Chunks.AddRange(chunks);
        document.MarkReady(timeProvider.GetUtcNow());
        await db.SaveChangesAsync(cancellationToken);

        await transaction.CommitAsync(cancellationToken);
    }

    private async Task FailAsync(Guid documentId, string error)
    {
        // Forget whatever the failed step left in the change tracker (e.g. unsaved chunks),
        // so only the status change is saved. No cancellation token: always record the failure.
        db.ChangeTracker.Clear();
        var document = await db.Documents.FirstAsync(
            d => d.Id == documentId,
            CancellationToken.None
        );
        document.MarkFailed(error);
        await db.SaveChangesAsync(CancellationToken.None);
        await NotifyAsync(document, progress: null, CancellationToken.None);
    }

    /// <summary>Tells the browsers of this tenant (via the Api) after each saved status change.</summary>
    private Task NotifyAsync(
        Document document,
        double? progress,
        CancellationToken cancellationToken
    ) =>
        statusNotifier.NotifyAsync(
            new DocumentStatusChanged(
                document.TenantId,
                document.Id,
                document.Status,
                progress,
                document.Error
            ),
            cancellationToken
        );
}
