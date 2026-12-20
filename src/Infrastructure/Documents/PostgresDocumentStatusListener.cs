using System.Text.Json;
using System.Threading.Channels;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;
using TenantRag.Application.Documents;

namespace TenantRag.Infrastructure.Documents;

/// <summary>
/// Runs in the Api: keeps one connection open with LISTEN document_status and hands every change
/// to the broadcaster (SignalR). Reconnects by itself if the connection drops.
/// Events sent while it is reconnecting are lost; the browser reloads the list when it reconnects.
/// </summary>
public sealed class PostgresDocumentStatusListener(
    string connectionString,
    IDocumentStatusBroadcaster broadcaster,
    ILogger<PostgresDocumentStatusListener> logger
) : BackgroundService
{
    private readonly TaskCompletionSource _listening = new(
        TaskCreationOptions.RunContinuationsAsynchronously
    );

    /// <summary>Completes once the first LISTEN is active (tests wait for it before sending).</summary>
    public Task Listening => _listening.Task;

    public TimeSpan ReconnectDelay { get; init; } = TimeSpan.FromSeconds(5);

    protected override async Task ExecuteAsync(CancellationToken cancellationToken)
    {
        // Npgsql raises notifications on its own thread and synchronously; a queue lets the
        // SignalR sends run async without ever blocking the connection.
        var queue = Channel.CreateBounded<DocumentStatusChanged>(
            new BoundedChannelOptions(1000)
            {
                FullMode = BoundedChannelFullMode.DropOldest,
                SingleReader = true,
            }
        );

        var forwarding = ForwardAsync(queue.Reader);

        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                await ListenAsync(queue.Writer, cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogWarning(
                    ex,
                    "Lost the document status connection, reconnecting in {Delay}",
                    ReconnectDelay
                );
                try
                {
                    await Task.Delay(ReconnectDelay, cancellationToken);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
            }
        }

        queue.Writer.TryComplete();
        await forwarding;
    }

    private async Task ListenAsync(
        ChannelWriter<DocumentStatusChanged> writer,
        CancellationToken cancellationToken
    )
    {
        // Keepalive: notices a dead server while we are only waiting, so we can reconnect.
        var builder = new NpgsqlConnectionStringBuilder(connectionString) { KeepAlive = 30 };
        await using var connection = new NpgsqlConnection(builder.ConnectionString);
        await connection.OpenAsync(cancellationToken);

        connection.Notification += (_, e) =>
        {
            if (TryRead(e.Payload) is { } change)
            {
                writer.TryWrite(change);
            }
        };

        await using (
            var listen = new NpgsqlCommand(
                $"LISTEN {PostgresDocumentStatusNotifier.Channel}",
                connection
            )
        )
        {
            await listen.ExecuteNonQueryAsync(cancellationToken);
        }

        logger.LogInformation("Listening for document status changes");
        _listening.TrySetResult();

        while (true)
        {
            await connection.WaitAsync(cancellationToken);
        }
    }

    private async Task ForwardAsync(ChannelReader<DocumentStatusChanged> reader)
    {
        await foreach (var change in reader.ReadAllAsync())
        {
            try
            {
                await broadcaster.BroadcastAsync(change, CancellationToken.None);
            }
            catch (Exception ex)
            {
                logger.LogWarning(
                    ex,
                    "Could not broadcast status of document {DocumentId}",
                    change.DocumentId
                );
            }
        }
    }

    private DocumentStatusChanged? TryRead(string payload)
    {
        try
        {
            return JsonSerializer.Deserialize<DocumentStatusChanged>(
                payload,
                PostgresDocumentStatusNotifier.Json
            );
        }
        catch (JsonException ex)
        {
            logger.LogWarning(ex, "Ignored an unreadable document status message");
            return null;
        }
    }
}
