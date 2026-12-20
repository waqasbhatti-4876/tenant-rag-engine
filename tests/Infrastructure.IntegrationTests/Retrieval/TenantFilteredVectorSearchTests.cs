using System.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Org.BouncyCastle.Pqc.Crypto.Lms;
using Pgvector;
using TenantRag.Application.Retrieval;
using TenantRag.Domain.Tenants;
using TenantRag.Infrastructure.IntegrationTests.Fixtures;

namespace TenantRag.Infrastructure.IntegrationTests.Retrieval;

/// <summary>
/// ADR-004 verification: all tenants share one HNSW index, and a medium or tiny tenant next to a
/// large one must still get a full result set. The seeding (about a minute) is in <see cref="TenantsOfDifferentSizesFixture"/>.
/// </summary>
public sealed class TenantFilteredVectorSearchTests(TenantsOfDifferentSizesFixture fixture)
    : IClassFixture<TenantsOfDifferentSizesFixture>
{
    private const int Dimensions = 1536;
    private const int Limit = 30;
    private const string NoKeywordMatch = "zyxwvut"; // so only the vector search contributes
    private static readonly float[] QuestionVector = RandomVector(seed: 42);

    private PostgresFixture Db => fixture.Db;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("large")]
    [InlineData("medium")]
    [InlineData("tiny")]
    public async Task Every_tenant_gets_a_full_result_set_of_its_own_chunks(string name)
    {
        var tenant = fixture.Tenants[name];

        var hits = await SearchAs(tenant);

        Assert.Equal(Limit, hits.Count);
        Assert.All(hits, h => Assert.NotNull(h.VectorRank));
        Assert.Equal([tenant.Id], await TenantsOf(hits));
    }

    [Fact]
    public async Task Without_iterative_scan_the_hnsw_index_returns_too_few_rows()
    {
        // The problem ADR-004 solves: the index finds the 100 nearest chunks of ALL tenants (ef_search),
        // then the tenant filter keeps the medium tenant's ~4% of them. pgvector 1.0 turns iterative
        // scans on by default (strict_order); this shows what happens if anyone turns them off.
        var (rows, plan) = await VectorQueryThroughHnsw(
            fixture.Tenants["medium"].Id,
            iterativeScan: "off"
        );

        Assert.Contains("ix_chunks_embedding", plan);
        Assert.InRange(rows, 0, Limit - 1);
    }

    [Fact]
    public async Task With_iterative_scan_the_hnsw_index_returns_a_full_result_set()
    {
        var (rows, plan) = await VectorQueryThroughHnsw(
            fixture.Tenants["medium"].Id,
            iterativeScan: "relaxed_order"
        );

        Assert.Contains("ix_chunks_embedding", plan);
        Assert.Equal(Limit, rows);
    }

    [Fact]
    public async Task Measures_search_latency()
    {
        // Not a pass/fail check (shared CI machines are noisy): the numbers go into 07-evals-and-finops.md.
        foreach (var (name, tenant) in fixture.Tenants)
        {
            var timings = new List<double>();
            for (var run = 0; run < 25; run++)
            {
                var watch = Stopwatch.StartNew();
                await SearchAs(tenant, RandomVector(seed: run));
                timings.Add(watch.Elapsed.TotalMilliseconds);
            }

            var sorted = timings.Skip(5).Order().ToList(); // the first runs warm up caches
            var p95 = sorted[(int)Math.Ceiling(sorted.Count * 0.95) - 1];
            TestContext.Current.SendDiagnosticMessage(
                $"hybrid search {name}: p50 {sorted[sorted.Count / 2]:F1} ms, p95 {p95:F1} ms"
            );
        }
    }

    private async Task<IReadOnlyList<SearchHit>> SearchAs(Tenant tenant, float[]? vector = null)
    {
        await using var scope = Db.CreateScope(tenant.Id);
        var search = scope.ServiceProvider.GetRequiredService<IHybridSearch>();
        return await search.SearchAsync(NoKeywordMatch, vector ?? QuestionVector, Limit, Ct);
    }

    private async Task<List<Guid>> TenantsOf(IReadOnlyList<SearchHit> hits)
    {
        var ids = hits.Select(h => h.ChunkId).ToArray();
        await using var migrator = Db.CreateMigrationContext();
        // The EF tenant filter applies to this context too (no tenant set): switch it off, migrator has no RLS.
        return await migrator
            .Chunks.IgnoreQueryFilters()
            .Where(c => ids.Contains(c.Id))
            .Select(c => c.TenantId)
            .Distinct()
            .ToListAsync(Ct);
    }

    /// <summary>
    /// For a medium or tiny tenant the planner prefers the tenant_id index plus an exact sort (also correct).
    /// To test the HNSW path, drop that index inside a transaction that is rolled back afterwards.
    /// </summary>
    private async Task<(int Rows, string Plan)> VectorQueryThroughHnsw(
        Guid tenantId,
        string iterativeScan
    )
    {
        await using var migrator = Db.CreateMigrationContext();
        await using var transaction = await migrator.Database.BeginTransactionAsync(Ct);
        await migrator.Database.ExecuteSqlRawAsync("DROP INDEX ix_chunks_tenant_id;", Ct);
        await migrator.Database.ExecuteSqlAsync(
            $"""
            SELECT set_config('hnsw.iterative_scan', {iterativeScan}, true),
                   set_config('hnsw.ef_search', '100', true),
                   set_config('enable_seqscan', 'off', true)
            """,
            Ct
        );

        var vector = new Vector(QuestionVector);
        var plan = await migrator
            .Database.SqlQuery<string>(
                $"""
                EXPLAIN SELECT id FROM chunks
                WHERE tenant_id = {tenantId} AND kind = 'Child' AND embedding IS NOT NULL
                ORDER BY embedding <=> {vector} LIMIT {Limit}
                """
            )
            .ToListAsync(Ct);
        var rows = await migrator
            .Database.SqlQuery<Guid>(
                $"""
                SELECT id AS "Value" FROM chunks
                WHERE tenant_id = {tenantId} AND kind = 'Child' AND embedding IS NOT NULL
                ORDER BY embedding <=> {vector} LIMIT {Limit}
                """
            )
            .CountAsync(Ct);

        await transaction.RollbackAsync(Ct);
        return (rows, string.Join('\n', plan));
    }

    private static float[] RandomVector(int seed)
    {
        var random = new Random(seed);
        return Enumerable
            .Range(0, Dimensions)
            .Select(_ => (float)random.NextDouble() - 0.5f)
            .ToArray();
    }
}
