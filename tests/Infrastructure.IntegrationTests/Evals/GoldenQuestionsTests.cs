using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TenantRag.Application.Evals;
using TenantRag.Domain.Documents;
using TenantRag.Domain.Evals;
using TenantRag.Domain.Tenants;
using TenantRag.Domain.Users;
using TenantRag.Infrastructure.IntegrationTests.Fixtures;

namespace TenantRag.Infrastructure.IntegrationTests.Evals;

public sealed class GoldenQuestionsTests(PostgresFixture db)
    : IClassFixture<PostgresFixture>,
        IAsyncLifetime
{
    private static readonly DateTimeOffset Now = new(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);

    private Tenant _acme = null!;
    private Tenant _globex = null!;
    private Document _report = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _acme = Tenant.Create("Acme", $"acme-{Guid.CreateVersion7():N}", 10m, Now);
        _globex = Tenant.Create("Globex", $"globex-{Guid.CreateVersion7():N}", 10m, Now);
        var alice = NewUser(_acme, "alice");
        var bob = NewUser(_globex, "bob");
        _report = ParsedDocument(_acme, alice, "report.pdf", pages: 105);
        var globexReport = ParsedDocument(_globex, bob, "globex.pdf", pages: 20);

        await using var migrator = db.CreateMigrationContext();
        migrator.AddRange(_acme, _globex, alice, bob, _report, globexReport);
        await migrator.SaveChangesAsync(Ct);
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    [Fact]
    public async Task Importing_saves_the_questions_with_their_document_and_arrays()
    {
        var import = await ImportAsync(
            _acme,
            Lookup("nw-001", pages: [11, 20]),
            NotInTheDocuments("nw-002")
        );

        Assert.Equal(new GoldenImport(2, 0, 0, 0, []), import);
        var saved = await ListAsync(_acme);
        Assert.Equal(["nw-001", "nw-002"], saved.Select(q => q.Key));
        Assert.Equal("report.pdf", saved[0].ExpectedDocument);
        Assert.Equal([11, 20], saved[0].ExpectedPages);
        Assert.Equal(["99.5"], saved[0].MustContain);
        Assert.Equal(GoldenCategory.Unanswerable, saved[1].Category);
        Assert.Null(saved[1].ExpectedDocument);
    }

    [Fact]
    public async Task Importing_again_matches_the_questions_by_key()
    {
        await ImportAsync(_acme, Lookup("nw-001"), Lookup("nw-002"), Lookup("nw-003"));
        var before = await ListAsync(_acme);

        // nw-001 as it was, nw-002 on another page, nw-003 taken out, nw-004 new.
        var import = await ImportAsync(
            _acme,
            Lookup("nw-001"),
            Lookup("nw-002", pages: [12]),
            Lookup("nw-004")
        );

        Assert.Equal(new GoldenImport(1, 1, 1, 1, []), import);
        var after = await ListAsync(_acme);
        Assert.Equal(["nw-001", "nw-002", "nw-004"], after.Select(q => q.Key));
        Assert.Equal(before[1].Id, after[1].Id); // the same question, so its eval results stay linked
        Assert.Equal([12], after[1].ExpectedPages);
    }

    [Fact]
    public async Task A_file_with_a_problem_changes_nothing()
    {
        await ImportAsync(_acme, Lookup("nw-001"));

        var import = await ImportAsync(_acme, Lookup("nw-001"), Lookup("nw-002", pages: [200]));

        Assert.Equal(
            ["nw-002: page 200 is after the last page (105) of \"report.pdf\"."],
            import.Problems
        );
        Assert.Equal(["nw-001"], (await ListAsync(_acme)).Select(q => q.Key));
    }

    [Fact]
    public async Task Another_tenants_documents_and_questions_are_out_of_reach()
    {
        await ImportAsync(_acme, Lookup("nw-001"));

        // Globex has a globex.pdf, but not Acme's report.pdf.
        var import = await ImportAsync(_globex, Lookup("ct-001"));

        Assert.Equal(["ct-001: there is no document \"report.pdf\"."], import.Problems);
        Assert.Empty(await ListAsync(_globex));
    }

    [Fact]
    public async Task Deleting_the_document_deletes_its_questions()
    {
        var tenant = Tenant.Create("Initech", $"initech-{Guid.CreateVersion7():N}", 10m, Now);
        var peter = NewUser(tenant, "peter");
        var memo = ParsedDocument(tenant, peter, "report.pdf", pages: 105);
        await using (var migrator = db.CreateMigrationContext())
        {
            migrator.AddRange(tenant, peter, memo);
            await migrator.SaveChangesAsync(Ct);
        }
        await ImportAsync(tenant, Lookup("in-001"), NotInTheDocuments("in-002"));

        await using (var migrator = db.CreateMigrationContext())
        {
            await migrator
                .Documents.IgnoreQueryFilters()
                .Where(d => d.Id == memo.Id)
                .ExecuteDeleteAsync(Ct);
        }

        Assert.Equal(["in-002"], (await ListAsync(tenant)).Select(q => q.Key));
    }

    private async Task<GoldenImport> ImportAsync(
        Tenant tenant,
        params GoldenQuestionInput[] questions
    )
    {
        await using var scope = db.CreateScope(tenant.Id);
        var golden = scope.ServiceProvider.GetRequiredService<IGoldenQuestions>();
        return await golden.ImportAsync(questions, Ct);
    }

    private async Task<IReadOnlyList<GoldenQuestionView>> ListAsync(Tenant tenant)
    {
        await using var scope = db.CreateScope(tenant.Id);
        var golden = scope.ServiceProvider.GetRequiredService<IGoldenQuestions>();
        return await golden.ListAsync(Ct);
    }

    private static GoldenQuestionInput Lookup(string key, int[]? pages = null) =>
        new(
            key,
            "What was the occupancy rate at the end of 2025?",
            GoldenCategory.Lookup,
            "99.5%.",
            "report.pdf",
            pages ?? [11],
            ["99.5"],
            []
        );

    private static GoldenQuestionInput NotInTheDocuments(string key) =>
        new(
            key,
            "What was Prologis's occupancy rate?",
            GoldenCategory.Unanswerable,
            "I couldn't find this in your documents.",
            null,
            null,
            null,
            null
        );

    private static Document ParsedDocument(Tenant tenant, User owner, string name, int pages)
    {
        var document = Document.Create(
            tenant.Id,
            owner.Id,
            name,
            Guid.CreateVersion7().ToString("N"),
            100,
            Now
        );
        document.StartParsing();
        document.StartChunking(pages);
        return document;
    }

    private static User NewUser(Tenant tenant, string name) =>
        User.Create(
            tenant.Id,
            $"{name}-{Guid.CreateVersion7():N}@test.demo",
            "hash",
            name,
            UserRole.TenantAdmin,
            Now
        );
}
