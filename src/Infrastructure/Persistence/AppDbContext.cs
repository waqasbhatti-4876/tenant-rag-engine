using System.Reflection;
using Microsoft.EntityFrameworkCore;
using TenantRag.Application.Tenancy;
using TenantRag.Domain.Chat;
using TenantRag.Domain.Chunks;
using TenantRag.Domain.Common;
using TenantRag.Domain.Documents;
using TenantRag.Domain.Evals;
using TenantRag.Domain.Tenants;
using TenantRag.Domain.Usage;
using TenantRag.Domain.Users;

namespace TenantRag.Infrastructure.Persistence;

public sealed class AppDbContext(
    DbContextOptions<AppDbContext> options,
    ITenantContext tenantContext
) : DbContext(options)
{
    public const string TenantFilter = "Tenant";

    public DbSet<Tenant> Tenants => Set<Tenant>();
    public DbSet<TenantApiKey> TenantApiKeys => Set<TenantApiKey>();
    public DbSet<User> Users => Set<User>();
    public DbSet<Document> Documents => Set<Document>();
    public DbSet<Chunk> Chunks => Set<Chunk>();
    public DbSet<LlmCall> LlmCalls => Set<LlmCall>();
    public DbSet<ChatSession> ChatSessions => Set<ChatSession>();
    public DbSet<Message> Messages => Set<Message>();
    public DbSet<MessageCitation> MessageCitations => Set<MessageCitation>();
    public DbSet<GoldenQuestion> GoldenQuestions => Set<GoldenQuestion>();
    public DbSet<EvalRun> EvalRuns => Set<EvalRun>();
    public DbSet<EvalResult> EvalResults => Set<EvalResult>();

    // Read by the query filters on every query (EF re-evaluates it per DbContext instance).
    private Guid? CurrentTenantId => tenantContext.TenantId;

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasPostgresExtension("vector");
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(AppDbContext).Assembly);

        // The tenant itself: you can only see your own tenant row.
        modelBuilder.Entity<Tenant>().HasQueryFilter(TenantFilter, t => t.Id == CurrentTenantId);

        // Every ITenantOwned entity gets the same filter automatically.
        var applyFilter = typeof(AppDbContext).GetMethod(
            nameof(ApplyTenantFilter),
            BindingFlags.Instance | BindingFlags.NonPublic
        )!;

        foreach (
            var entityType in modelBuilder
                .Model.GetEntityTypes()
                .Where(e => typeof(ITenantOwned).IsAssignableFrom(e.ClrType))
        )
        {
            applyFilter.MakeGenericMethod(entityType.ClrType).Invoke(this, [modelBuilder]);
        }
    }

    private void ApplyTenantFilter<TEntity>(ModelBuilder modelBuilder)
        where TEntity : class, ITenantOwned
    {
        modelBuilder
            .Entity<TEntity>()
            .HasQueryFilter(TenantFilter, e => e.TenantId == CurrentTenantId);
    }
}
