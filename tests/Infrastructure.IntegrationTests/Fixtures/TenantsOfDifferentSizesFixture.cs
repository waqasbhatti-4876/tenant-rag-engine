using Microsoft.EntityFrameworkCore;

using TenantRag.Domain.Documents;
using TenantRag.Domain.Tenants;
using TenantRag.Domain.Users;

namespace TenantRag.Infrastructure.IntegrationTests.Fixtures;

/// <summary>
/// One Postgres with three tenants of very different sizes: 50,000 / 2,000 / 100 chunks.
/// A class fixture, so the slow seeding runs once for the whole test class, not once per test.
/// </summary>
public sealed class TenantsOfDifferentSizesFixture : IAsyncLifetime
{
    private const int Dimensions = 1536;
    private static readonly DateTimeOffset Now = new(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);

    public PostgresFixture Db { get; } = new();

    public Dictionary<string, Tenant> Tenants { get; } = [];

    public ValueTask DisposeAsync()
    {
        return Db.DisposeAsync();
    }

    public async ValueTask InitializeAsync()
    {
        await Db.InitializeAsync();
        var ct = TestContext.Current.CancellationToken;

        await using var migrator = Db.CreateMigrationContext();
        migrator.Database.SetCommandTimeout(TimeSpan.FromMinutes(5));

        var seeds = new List<(Guid TenantId, Guid DocumentId, int Chunks)>();
        foreach (
            var (name, chunks) in new[] { ("large", 50_000), ("medium", 2_000), ("tiny", 100) }
        )
        {
            var tenant = Tenant.Create(name, $"{name}-{Guid.CreateVersion7():N}", 10m, Now);
            var user = User.Create(
                tenant.Id,
                $"{name}-{Guid.CreateVersion7():N}@test",
                "hash",
                name,
                UserRole.TenantUser,
                Now
            );
            var document = Document.Create(
                tenant.Id,
                user.Id,
                $"{name}.pdf",
                Guid.CreateVersion7().ToString("N"),
                100,
                Now
            );
            migrator.AddRange(tenant, user, document);
            Tenants[name] = tenant;
            seeds.Add((tenant.Id, document.Id, chunks));
        }
        await migrator.SaveChangesAsync(ct);

        // Adding rows one by one to an HNSW index is slow: drop it, load everything, build it once.
        await migrator.Database.ExecuteSqlRawAsync("DROP INDEX ix_chunks_embedding;", ct);
        foreach (var (tenantId, documentId, chunks) in seeds)
        {
            // Random vectors, made in the database. "WHERE g > 0" ties the inner query to each row;
            // without it Postgres computes one vector and gives every row the same one.
            await migrator.Database.ExecuteSqlAsync(
                $"""
                INSERT INTO chunks (id, tenant_id, document_id, kind, ordinal, content, token_count,
                                    page_start, page_end, bboxes, embedding, embedding_model)
                SELECT uuidv7(), {tenantId}, {documentId}, 'Child', g, 'Seed chunk ' || g, 10, 1, 1, '[]',
                       (SELECT array_agg(random()::real - 0.5) FROM generate_series(1, {Dimensions}) WHERE g > 0)::vector,
                       'random'
                FROM generate_series(1, {chunks}) AS g
                """,
                ct
            );
        }

        // Same index type and operator as the migration, with cheaper build settings (m, ef_construction):
        // they change recall, not how the tenant filter behaves. No parallel build: Docker's /dev/shm is too small.
        await migrator.Database.ExecuteSqlRawAsync(
            """
            SET maintenance_work_mem = '512MB';
            SET max_parallel_maintenance_workers = 0;
            CREATE INDEX ix_chunks_embedding ON chunks USING hnsw (embedding vector_cosine_ops)
                WITH (m = 8, ef_construction = 32);
            ANALYZE chunks;
            """,
            ct
        );
    }
}
