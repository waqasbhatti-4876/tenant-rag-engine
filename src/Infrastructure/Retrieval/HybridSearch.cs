using Microsoft.EntityFrameworkCore;
using Pgvector;
using TenantRag.Application.Retrieval;
using TenantRag.Application.Tenancy;
using TenantRag.Infrastructure.Persistence;

namespace TenantRag.Infrastructure.Retrieval;

/// <summary>
/// The one place that runs the hybrid search SQL (04 §3). Keeps the ADR-004 safeguards together:
/// iterative index scan, explicit tenant filter, re-sort after the scan.
/// </summary>
public sealed class HybridSearch(AppDbContext db, ITenantContext tenantContext) : IHybridSearch
{
    /// <summary>How many rows each search (vector, full-text) passes to the fusion.</summary>
    public const int CandidatesPerSearch = 50;

    /// <summary>The usual RRF constant: smooths the gap between rank 1 and rank 2.</summary>
    public const int RrfK = 60;

    public async Task<IReadOnlyList<SearchHit>> SearchAsync(
        string queryText,
        float[] queryVector,
        int limit,
        CancellationToken cancellationToken
    )
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(queryText);
        ArgumentNullException.ThrowIfNull(queryVector);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limit);

        // RLS would return nothing without a tenant; failing loudly is easier to debug.
        var tenantId = tenantContext.TenantId
            ?? throw new InvalidOperationException("Hybrid search needs a tenant.");

        // ADR-004: relaxed_order is faster than pgvector's default (strict_order); the ROW_NUMBER below
        // re-sorts. ef_search 100 finds better neighbours than the default 40. SET LOCAL ends with the transaction.
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await db.Database.ExecuteSqlRawAsync(
            "SET LOCAL hnsw.iterative_scan = relaxed_order; SET LOCAL hnsw.ef_search = 100;",
            cancellationToken
        );

        var vector = new Vector(queryVector);

        // 'Child' is how EF stores ChunkKind.Child (enum as string).
        // Keywords: plainto_tsquery turns any text into plain words (no operators, so nothing to inject),
        // joined with AND. A question almost never has ALL its words in one chunk, so switch to OR:
        // a chunk matches on any word, and ts_rank_cd ranks chunks with more (and closer) words higher.
        var hits = await db
            .Database.SqlQuery<SearchHit>(
                $"""
                WITH vec AS MATERIALIZED (
                  SELECT id, ROW_NUMBER() OVER (ORDER BY distance) AS rnk
                  FROM (
                    SELECT id, embedding <=> {vector} AS distance
                    FROM chunks
                    WHERE tenant_id = {tenantId} AND kind = 'Child' AND embedding IS NOT NULL
                    ORDER BY embedding <=> {vector}
                    LIMIT {CandidatesPerSearch}
                  ) v
                ),
                fts AS MATERIALIZED (
                  SELECT id, ROW_NUMBER() OVER (ORDER BY ts_rank_cd(content_tsv, query.q) DESC, id) AS rnk
                  FROM chunks,
                       (SELECT replace(plainto_tsquery('english', {queryText})::text, ' & ', ' | ')::tsquery AS q) AS query
                  WHERE tenant_id = {tenantId} AND kind = 'Child' AND content_tsv @@ query.q
                  ORDER BY ts_rank_cd(content_tsv, query.q) DESC, id
                  LIMIT {CandidatesPerSearch}
                )
                SELECT COALESCE(vec.id, fts.id) AS chunk_id,
                       (COALESCE(1.0 / ({RrfK} + vec.rnk), 0) + COALESCE(1.0 / ({RrfK} + fts.rnk), 0))::float8 AS score,
                       vec.rnk::int AS vector_rank,
                       fts.rnk::int AS text_rank,
                       c.content
                FROM vec
                FULL OUTER JOIN fts ON vec.id = fts.id
                JOIN chunks c ON c.id = COALESCE(vec.id, fts.id)
                ORDER BY score DESC, chunk_id
                LIMIT {limit}
                """
            )
            .ToListAsync(cancellationToken);

        await transaction.CommitAsync(cancellationToken);
        return hits;
    }
}
