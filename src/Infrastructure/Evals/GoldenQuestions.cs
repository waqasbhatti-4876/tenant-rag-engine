using Microsoft.EntityFrameworkCore;
using TenantRag.Application.Evals;
using TenantRag.Application.Tenancy;
using TenantRag.Domain.Evals;
using TenantRag.Infrastructure.Persistence;

namespace TenantRag.Infrastructure.Evals;

/// <summary>The golden set in Postgres. The tenant filter and RLS apply to every query (ADR-001).</summary>
public sealed class GoldenQuestions(AppDbContext db, ITenantContext tenantContext)
    : IGoldenQuestions
{
    public async Task<GoldenImport> ImportAsync(
        IReadOnlyList<GoldenQuestionInput> questions,
        CancellationToken cancellationToken
    )
    {
        var tenantId = tenantContext.TenantId
            ?? throw new InvalidOperationException("A golden set belongs to a tenant.");

        var documents = await db
            .Documents.AsNoTracking()
            .Select(d => new GoldenDocument(d.Id, d.FileName, d.PageCount))
            .ToListAsync(cancellationToken);
        var check = GoldenSet.Check(questions, documents);
        if (check.Problems.Count > 0)
            return GoldenImport.Failed(check.Problems);

        var saved = await db.GoldenQuestions.ToDictionaryAsync(q => q.Key, cancellationToken);
        int added = 0,
            changed = 0,
            unchanged = 0;
        foreach (var (key, entry) in check.Entries)
        {
            if (!saved.Remove(key, out var question))
            {
                db.GoldenQuestions.Add(GoldenQuestion.Create(tenantId, key, entry));
                added++;
            }
            else if (question.Change(entry))
            {
                changed++;
            }
            else
            {
                unchanged++;
            }
        }

        // What is left was taken out of the file.
        db.GoldenQuestions.RemoveRange(saved.Values);
        await db.SaveChangesAsync(cancellationToken);
        return new GoldenImport(added, changed, unchanged, saved.Count, []);
    }

    public async Task<IReadOnlyList<GoldenQuestionView>> ListAsync(
        CancellationToken cancellationToken
    ) =>
        await db
            .GoldenQuestions.AsNoTracking()
            .OrderBy(q => q.Key)
            .Select(q => new GoldenQuestionView(
                q.Id,
                q.Key,
                q.Question,
                q.Category,
                q.ExpectedAnswer,
                db.Documents.Where(d => d.Id == q.ExpectedDocumentId)
                    .Select(d => d.FileName)
                    .FirstOrDefault(),
                q.ExpectedPages,
                q.MustContain,
                q.MustNotContain
            ))
            .ToListAsync(cancellationToken);
}
