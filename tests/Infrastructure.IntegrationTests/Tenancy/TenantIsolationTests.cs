using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using TenantRag.Domain.Documents;
using TenantRag.Domain.Tenants;
using TenantRag.Domain.Users;
using TenantRag.Infrastructure.IntegrationTests.Fixtures;
using TenantRag.Infrastructure.Persistence;

namespace TenantRag.Infrastructure.IntegrationTests.Tenancy;

public sealed class TenantIsolationTests(PostgresFixture db)
    : IClassFixture<PostgresFixture>,
        IAsyncLifetime
{
    private static readonly DateTimeOffset Now = new DateTimeOffset(
        2026,
        1,
        1,
        12,
        0,
        0,
        TimeSpan.Zero
    );

    private Tenant _acme = null!;
    private Tenant _globex = null!;
    private Document _acmeDocument = null!;
    private Document _globexDocument = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>Seed two tenants with one user and one document each (as migrator: RLS does not apply).</summary>
    public async ValueTask InitializeAsync()
    {
        _acme = Tenant.Create("Acme", $"acme-{Guid.CreateVersion7():N}", 10m, Now);
        _globex = Tenant.Create("Globex", $"globex-{Guid.CreateVersion7():N}", 10m, Now);
        var alice = User.Create(
            _acme.Id,
            $"alice-{Guid.CreateVersion7():N}@globex.test",
            "hash",
            "Alice",
            UserRole.TenantUser,
            Now
        );
        var bob = User.Create(
            _globex.Id,
            $"bob-{Guid.CreateVersion7():N}@globex.test",
            "hash",
            "Bob",
            UserRole.TenantUser,
            Now
        );
        _acmeDocument = Document.Create(_acme.Id, alice.Id, "acme-policy.pdf", "aaa", 100, Now);
        _globexDocument = Document.Create(
            _globex.Id,
            bob.Id,
            "globex-secrets.pdf",
            "bbb",
            100,
            Now
        );

        await using var migrator = db.CreateMigrationContext();
        migrator.AddRange(_acme, _globex, alice, bob, _acmeDocument, _globexDocument);
        await migrator.SaveChangesAsync();
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    [Fact]
    public async Task Tenant_sees_only_its_own_documents()
    {
        await using var scope = db.CreateScope(_acme.Id);
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var documents = await context.Documents.ToListAsync(Ct);

        var document = Assert.Single(documents);
        Assert.Equal(_acmeDocument.Id, document.Id);
    }

    [Fact]
    public async Task No_tenant_sees_nothing()
    {
        await using var scope = db.CreateScope(tenantId: null);
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        Assert.Empty(await context.Documents.ToListAsync(Ct));
        Assert.Empty(await context.Tenants.ToListAsync(Ct));
    }

    [Fact]
    public async Task Rls_still_protects_when_the_ef_filter_is_switched_off()
    {
        await using var scope = db.CreateScope(_acme.Id);
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        // Simulates a developer mistake: the app-level filter is bypassed.
        var documents = await context
            .Documents.IgnoreQueryFilters([AppDbContext.TenantFilter])
            .Where(d => d.Id == _globexDocument.Id)
            .ToListAsync(Ct);

        Assert.Empty(documents);
    }

    [Fact]
    public async Task Rls_still_protects_raw_sql()
    {
        await using var scope = db.CreateScope(_acme.Id);
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var fileNames = await context
            .Database.SqlQuery<string>($"SELECT file_name AS \"Value\" FROM documents")
            .ToListAsync(Ct);

        Assert.Equal(["acme-policy.pdf"], fileNames);
    }

    [Fact]
    public async Task Cannot_write_a_row_into_another_tenant()
    {
        await using var scope = db.CreateScope(_acme.Id);
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        // Acme's session tries to save a document that belongs to Globex.
        context.Documents.Add(
            Document.Create(_globex.Id, Guid.CreateVersion7(), "planted.pdf", "ccc", 100, Now)
        );

        var error = await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync(Ct));
        var postgresError = Assert.IsType<PostgresException>(error.InnerException);
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, postgresError.SqlState);
    }

    [Fact]
    public async Task A_new_scope_does_not_inherit_the_previous_tenant()
    {
        // Pooled connections are reused: make sure Globex's setting never leaks into the next scope.
        await using (var globexScope = db.CreateScope(_globex.Id))
        {
            var globexContext = globexScope.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.Single(await globexContext.Documents.ToListAsync(Ct));
        }

        await using var anonymousScope = db.CreateScope(tenantId: null);
        var context = anonymousScope.ServiceProvider.GetRequiredService<AppDbContext>();

        var fileNames = await context
            .Database.SqlQuery<string>($"SELECT file_name AS \"Value\" FROM documents")
            .ToListAsync(Ct);

        Assert.Empty(fileNames);
    }

    [Fact]
    public async Task Every_table_with_a_tenant_id_has_row_level_security()
    {
        //Catches a new table (like llm_calls) whose migration forgot the RLS policy.
        await using var migrator = db.CreateMigrationContext();

        var unprotected = await migrator
            .Database.SqlQuery<string>(
                $"""
                SELECT c.relname AS "Value"
                FROM pg_class c
                JOIN pg_namespace n ON n.oid = c.relnamespace AND n.nspname = 'public'
                JOIN pg_attribute a ON a.attrelid = c.oid AND a.attname = 'tenant_id' AND NOT a.attisdropped
                WHERE c.relkind = 'r'
                  AND NOT (c.relrowsecurity AND EXISTS (SELECT 1 FROM pg_policy p WHERE p.polrelid = c.oid))
                """
            )
            .ToListAsync(Ct);

        Assert.Empty(unprotected);
    }

    [Theory]
    [InlineData("ALTER TABLE documents ADD COLUMN hacked int")]
    [InlineData("ALTER TABLE documents DISABLE ROW LEVEL SECURITY")]
    [InlineData("DROP TABLE documents")]
    [InlineData("TRUNCATE documents")] // TRUNCATE skips RLS, so app_user must not have it
    [InlineData("SET ROLE migrator")]
    [InlineData("ALTER ROLE app_user BYPASSRLS")]
    public async Task App_user_cannot_change_the_schema_or_get_around_rls(string sql)
    {
        await using var connection = new NpgsqlConnection(db.AppUserConnectionString);
        await connection.OpenAsync(Ct);
        await using var command = new NpgsqlCommand(sql, connection);

        var error = await Assert.ThrowsAsync<PostgresException>(() =>
            command.ExecuteNonQueryAsync(Ct)
        );

        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, error.SqlState);
    }
}
