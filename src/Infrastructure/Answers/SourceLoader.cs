using Microsoft.EntityFrameworkCore;
using TenantRag.Application.Answers;
using TenantRag.Domain.Chunks;
using TenantRag.Infrastructure.Persistence;

namespace TenantRag.Infrastructure.Answers;

/// <summary>Three small queries by primary key; the tenant filter and RLS apply to each (ADR-001).</summary>
public sealed class SourceLoader(AppDbContext db) : ISourceLoader
{
    public async Task<IReadOnlyList<Source>> LoadAsync(
        IReadOnlyList<Guid> childIdsBestFirst,
        CancellationToken cancellationToken
    )
    {
        if (childIdsBestFirst.Count == 0)
            return [];

        var children = await db
            .Chunks.AsNoTracking()
            .Where(c => childIdsBestFirst.Contains(c.Id) && c.Kind == ChunkKind.Child)
            .ToDictionaryAsync(c => c.Id, cancellationToken);

        var parentsId = children.Values.Select(c => c.ParentId!.Value).Distinct().ToList();
        var parents = await db
            .Chunks.AsNoTracking()
            .Where(c => parentsId.Contains(c.Id))
            .ToDictionaryAsync(c => c.Id, cancellationToken);

        var documentIds = parents.Values.Select(p => p.DocumentId).Distinct().ToList();
        var documentNames = await db
            .Documents.AsNoTracking()
            .Where(d => documentIds.Contains(d.Id))
            .ToDictionaryAsync(d => d.Id, d => d.FileName, cancellationToken);

        // The database returns rows in any order: put them back in the reranker's order.
        var ordered = childIdsBestFirst
            .Where(children.ContainsKey)
            .Select(id => children[id])
            .ToList();

        return SourceBuilder.Build(ordered, parents, documentNames);
    }
}
