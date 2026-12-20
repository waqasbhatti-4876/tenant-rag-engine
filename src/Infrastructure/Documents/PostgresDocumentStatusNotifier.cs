using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using TenantRag.Application.Documents;
using TenantRag.Infrastructure.Persistence;

namespace TenantRag.Infrastructure.Documents;

/// <summary>
/// Sends the change with Postgres NOTIFY. Every Api instance LISTENs on the channel
/// (<see cref="PostgresDocumentStatusListener"/>), so the Worker needs no direct line to the Api
/// and no extra message broker is needed (ADR-002: one Postgres for everything).
/// </summary>
public sealed class PostgresDocumentStatusNotifier(
    AppDbContext db,
    ILogger<PostgresDocumentStatusNotifier> logger
) : IDocumentStatusNotifier
{
    public const string Channel = "document_status";

    /// <summary>NOTIFY payloads must stay under 8000 bytes; error messages are cut well below that.</summary>
    private const int MaxErrorLength = 1000;

    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    public async Task NotifyAsync(DocumentStatusChanged change, CancellationToken cancellationToken)
    {
        if (change.Error is { Length: > MaxErrorLength } error)
        {
            change = change with { Error = error[..MaxErrorLength] };
        }

        var payload = JsonSerializer.Serialize(change, Json);
        try
        {
            await db.Database.ExecuteSqlAsync(
                $"SELECT pg_notify({Channel}, {payload})",
                cancellationToken
            );
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Best effort: the status is already saved, the browser sees it on its next refresh.
            logger.LogWarning(
                ex,
                "Could not announce status {Status} of document {DocumentId}",
                change.Status,
                change.DocumentId
            );
        }
    }
}
