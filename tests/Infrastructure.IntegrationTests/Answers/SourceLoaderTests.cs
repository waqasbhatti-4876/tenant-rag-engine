using Microsoft.Extensions.DependencyInjection;
using TenantRag.Application.Answers;
using TenantRag.Domain.Chunks;
using TenantRag.Domain.Documents;
using TenantRag.Domain.Tenants;
using TenantRag.Domain.Users;
using TenantRag.Infrastructure.IntegrationTests.Fixtures;

namespace TenantRag.Infrastructure.IntegrationTests.Answers;

public sealed class SourceLoaderTests(PostgresFixture db)
    : IClassFixture<PostgresFixture>,
        IAsyncLifetime
{
    private static readonly DateTimeOffset Now = new(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);

    private Tenant _acme = null!;
    private Chunk _results = null!;
    private Chunk _resultsA = null!;
    private Chunk _resultsB = null!;
    private Chunk _risksChild = null!;
    private Chunk _globexChild = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _acme = Tenant.Create("Acme", $"acme-{Guid.CreateVersion7():N}", 10m, Now);
        var globex = Tenant.Create("Globex", $"globex-{Guid.CreateVersion7():N}", 10m, Now);
        var alice = User.Create(
            _acme.Id,
            $"a-{Guid.CreateVersion7():N}@acme.test",
            "h",
            "A",
            UserRole.TenantUser,
            Now
        );
        var bob = User.Create(
            globex.Id,
            $"b-{Guid.CreateVersion7():N}@globex.test",
            "h",
            "B",
            UserRole.TenantUser,
            Now
        );
        var report = Document.Create(_acme.Id, alice.Id, "Acme Report 2024.pdf", "aaa", 100, Now);
        var globexReport = Document.Create(globex.Id, bob.Id, "Globex Report.pdf", "bbb", 100, Now);

        _results = Chunk.CreateParent(
            _acme.Id,
            report.Id,
            0,
            "Results",
            "Net income rose 8%.",
            900,
            12,
            13,
            []
        );
        var risks = Chunk.CreateParent(
            _acme.Id,
            report.Id,
            1,
            "Risks",
            "Rates may rise.",
            300,
            20,
            20,
            []
        );
        _resultsA = Child(_results, 12);
        _resultsB = Child(_results, 13);
        _risksChild = Child(risks, 20);

        var globexParent = Chunk.CreateParent(
            globex.Id,
            globexReport.Id,
            0,
            "Secret",
            "Globex secret.",
            50,
            1,
            1,
            []
        );
        _globexChild = Child(globexParent, 1);

        await using var migrator = db.CreateMigrationContext();
        migrator.AddRange(_acme, globex, alice, bob, report, globexReport);
        migrator.AddRange(
            _results,
            risks,
            _resultsA,
            _resultsB,
            _risksChild,
            globexParent,
            _globexChild
        );
        await migrator.SaveChangesAsync(Ct);
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    [Fact]
    public async Task Loads_parents_in_ranked_order_with_their_matching_children()
    {
        var sources = await LoadAsync(_risksChild.Id, _resultsB.Id, _resultsA.Id);

        Assert.Equal(["Rates may rise.", "Net income rose 8%."], sources.Select(s => s.Text));
        Assert.Equal([1, 2], sources.Select(s => s.Number));
        var results = sources[1];
        Assert.Equal("Acme Report 2024.pdf", results.DocumentName);
        Assert.Equal((12, 13), (results.PageStart, results.PageEnd));
        Assert.Equal([_resultsB.Id, _resultsA.Id], results.Matches.Select(m => m.ChunkId));
        Assert.Equal(13, results.Matches[0].BoundingBoxes[0].Page); // read back from jsonb
    }

    [Fact]
    public async Task Never_loads_another_tenants_chunk()
    {
        var sources = await LoadAsync(_globexChild.Id, _risksChild.Id);

        Assert.Equal(["Rates may rise."], sources.Select(s => s.Text));
    }

    [Fact]
    public async Task A_parent_id_is_not_a_child_and_unknown_ids_are_skipped()
    {
        var sources = await LoadAsync(_results.Id, Guid.CreateVersion7());

        Assert.Empty(sources);
    }

    private async Task<IReadOnlyList<Source>> LoadAsync(params Guid[] childIds)
    {
        await using var scope = db.CreateScope(_acme.Id);
        return await scope
            .ServiceProvider.GetRequiredService<ISourceLoader>()
            .LoadAsync(childIds, Ct);
    }

    private static Chunk Child(Chunk parent, int page) =>
        Chunk.CreateChild(
            parent,
            0,
            parent.Content,
            10,
            page,
            page,
            [new BoundingBox(page, 50, 100, 400, 14)]
        );
}
