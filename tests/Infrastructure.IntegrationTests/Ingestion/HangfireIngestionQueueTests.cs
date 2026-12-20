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

        await using var connection = new NpgsqlConnection(db.AppUserConnectionString);
        await connection.OpenAsync(Ct);
        await using var command = new NpgsqlCommand(
            "SELECT invocationdata::text, arguments::text FROM hangfire.job",
            connection
        );
        await using var reader = await command.ExecuteReaderAsync(Ct);

        Assert.True(await reader.ReadAsync(Ct));
        Assert.Contains("IngestDocumentJob", reader.GetString(0), StringComparison.Ordinal);
        Assert.Contains(documentId.ToString(), reader.GetString(1), StringComparison.Ordinal);
    }
}
