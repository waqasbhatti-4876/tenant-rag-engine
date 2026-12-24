using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using TenantRag.Application.Ingestion;
using TenantRag.Infrastructure.IntegrationTests.Fixtures;

namespace TenantRag.Infrastructure.IntegrationTests.Ingestion;

public sealed class HangfireIngestionQueueTests(PostgresFixture db) : IClassFixture<PostgresFixture>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Enqueue_stores_the_job_in_the_hangfire_schema_as_app_user()
    {
        // The same registration as the Api. Hangfire creates its tables on first use,
        // so this also proves app_user is allowed to (the AddHangfireSchema migration).
        await using var services = new ServiceCollection()
            .AddLogging()
            .AddIngestionQueue(db.AppUserConnectionString)
            .BuildServiceProvider();
        var tenantId = Guid.CreateVersion7();
        var documentId = Guid.CreateVersion7();

        await using (var scope = services.CreateAsyncScope())
        {
            scope
                .ServiceProvider.GetRequiredService<IIngestionQueue>()
                .Enqueue(tenantId, documentId);
        }

        var (job, arguments) = await FindJobAsync(documentId.ToString());
        Assert.Contains("IngestDocumentJob", job, StringComparison.Ordinal);
        Assert.Contains(documentId.ToString(), arguments, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_file_deletion_is_stored_as_a_job_for_the_worker()
    {
        await using var services = new ServiceCollection()
            .AddLogging()
            .AddIngestionQueue(db.AppUserConnectionString)
            .BuildServiceProvider();
        var storageKey = $"tenants/{Guid.CreateVersion7()}/documents/{Guid.CreateVersion7()}.pdf";

        await using (var scope = services.CreateAsyncScope())
        {
            scope
                .ServiceProvider.GetRequiredService<IIngestionQueue>()
                .EnqueueFileDeletion(storageKey);
        }

        var (job, _) = await FindJobAsync(storageKey);
        Assert.Contains("DeleteDocumentFileJob", job, StringComparison.Ordinal);
    }

    /// <summary>The job whose arguments contain this value: the tests of this class share one database.</summary>
    private async Task<(string Job, string Arguments)> FindJobAsync(string argument)
    {
        await using var connection = new NpgsqlConnection(db.AppUserConnectionString);
        await connection.OpenAsync(Ct);
        await using var command = new NpgsqlCommand(
            "SELECT invocationdata::text, arguments::text FROM hangfire.job WHERE arguments::text LIKE '%' || @argument || '%'",
            connection
        );
        command.Parameters.AddWithValue("argument", argument);
        await using var reader = await command.ExecuteReaderAsync(Ct);

        Assert.True(await reader.ReadAsync(Ct));
        return (reader.GetString(0), reader.GetString(1));
    }
}
