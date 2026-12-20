using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using TenantRag.Application.Documents;
using TenantRag.Domain.Documents;
using TenantRag.Infrastructure.Documents;
using TenantRag.Infrastructure.IntegrationTests.Fixtures;
using TenantRag.Infrastructure.Persistence;

namespace TenantRag.Infrastructure.IntegrationTests.Documents;

/// <summary>NOTIFY from one connection (as the Worker does) reaches the LISTEN of another (as the Api does).</summary>
public sealed class DocumentStatusNotificationTests(PostgresFixture db)
    : IClassFixture<PostgresFixture>
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(15);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_status_change_reaches_the_listener()
    {
        var broadcaster = new RecordingBroadcaster();
        using var listener = CreateListener(broadcaster);
        await listener.StartAsync(Ct);
        await listener.Listening.WaitAsync(Timeout, Ct);

        var change = new DocumentStatusChanged(
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            DocumentStatus.Embedding,
            0.5,
            null
        );
        await NotifyAsync(change);

        Assert.Equal(change, await broadcaster.Next.WaitAsync(Timeout, Ct));
        await listener.StopAsync(Ct);
    }

    [Fact]
    public async Task A_long_error_is_shortened_to_fit_a_notification()
    {
        var broadcaster = new RecordingBroadcaster();
        using var listener = CreateListener(broadcaster);
        await listener.StartAsync(Ct);
        await listener.Listening.WaitAsync(Timeout, Ct);

        await NotifyAsync(
            new DocumentStatusChanged(
                Guid.CreateVersion7(),
                Guid.CreateVersion7(),
                DocumentStatus.Failed,
                null,
                new string('x', 10_000)
            )
        );

        Assert.Equal(1000, (await broadcaster.Next.WaitAsync(Timeout, Ct)).Error!.Length);
        await listener.StopAsync(Ct);
    }

    [Fact]
    public async Task The_listener_reconnects_after_losing_its_connection()
    {
        var broadcaster = new RecordingBroadcaster();
        using var listener = CreateListener(broadcaster);
        await listener.StartAsync(Ct);
        await listener.Listening.WaitAsync(Timeout, Ct);

        // Kill the listening connection, as a database restart would.
        await using (var admin = new NpgsqlConnection(db.AppUserConnectionString))
        {
            await admin.OpenAsync(Ct);
            await using var kill = new NpgsqlCommand(
                "SELECT pg_terminate_backend(pid) FROM pg_stat_activity WHERE query LIKE 'LISTEN %' AND pid <> pg_backend_pid()",
                admin
            );
            await kill.ExecuteNonQueryAsync(Ct);
        }

        // Events sent while it reconnects are lost (documented), so keep sending until one arrives.
        var change = new DocumentStatusChanged(
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            DocumentStatus.Ready,
            1,
            null
        );
        var deadline = DateTime.UtcNow + Timeout;
        while (!broadcaster.Next.IsCompleted && DateTime.UtcNow < deadline)
        {
            await NotifyAsync(change);
            await Task.WhenAny(broadcaster.Next, Task.Delay(200, Ct));
        }

        Assert.Equal(change, await broadcaster.Next.WaitAsync(TimeSpan.FromSeconds(1), Ct));
        await listener.StopAsync(Ct);
    }

    private PostgresDocumentStatusListener CreateListener(RecordingBroadcaster broadcaster) =>
        new(
            db.AppUserConnectionString,
            broadcaster,
            NullLogger<PostgresDocumentStatusListener>.Instance
        )
        {
            ReconnectDelay = TimeSpan.FromMilliseconds(100),
        };

    private async Task NotifyAsync(DocumentStatusChanged change)
    {
        await using var scope = db.CreateScope(change.TenantId);
        var notifier = new PostgresDocumentStatusNotifier(
            scope.ServiceProvider.GetRequiredService<AppDbContext>(),
            NullLogger<PostgresDocumentStatusNotifier>.Instance
        );
        await notifier.NotifyAsync(change, Ct);
    }

    private sealed class RecordingBroadcaster : IDocumentStatusBroadcaster
    {
        private readonly TaskCompletionSource<DocumentStatusChanged> _first = new(
            TaskCreationOptions.RunContinuationsAsynchronously
        );

        /// <summary>The first change received.</summary>
        public Task<DocumentStatusChanged> Next => _first.Task;

        public Task BroadcastAsync(
            DocumentStatusChanged change,
            CancellationToken cancellationToken
        )
        {
            _first.TrySetResult(change);
            return Task.CompletedTask;
        }
    }
}
