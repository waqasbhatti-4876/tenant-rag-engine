using DotNet.Testcontainers.Builders;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TenantRag.Application.Tenancy;
using TenantRag.Infrastructure.Persistence;
using Testcontainers.PostgreSql;

namespace TenantRag.Infrastructure.IntegrationTests.Fixtures;

/// <summary>
/// Starts a real Postgres (same image + same init script as compose.yaml), runs the migrations
/// as migrator, and builds the app's real DI container connected as app_user.
/// One container per test class; thrown away afterwards.
/// </summary>
public sealed class PostgresFixture : IAsyncLifetime
{
    private const string MigratorPassword = "test-migrator-pw";
    private const string AppUserPassword = "test-app-user-pw";

    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder(
        "pgvector/pgvector:pg18"
    )
        .WithDatabase("tenantrag")
        .WithEnvironment("MIGRATOR_PASSWORD", MigratorPassword)
        .WithEnvironment("APP_USER_PASSWORD", AppUserPassword)
        .WithEnvironment("REPORTING_PASSWORD", "test-reporting-pw")
        .WithResourceMapping(
            FilePath.Of(InitScriptPath()),
            DirectoryPath.Of("/docker-entrypoint-initdb.d/")
        )
        .Build();

    private ServiceProvider _services = null!;

    public string MigratorConnectionString => ConnectionStringFor("migrator", MigratorPassword);

    public string AppUserConnectionString => ConnectionStringFor("app_user", AppUserPassword);

    public async ValueTask InitializeAsync()
    {
        await _container.StartAsync();

        await using (var migratorDb = CreateMigrationContext())
        {
            await migratorDb.Database.MigrateAsync();
        }

        _services = new ServiceCollection()
            .AddLogging() // services that log(AuthService) need an ILogger; nothing is written
            .AddInfrastructure(ConnectionStringFor("app_user", AppUserPassword))
            .BuildServiceProvider(validateScopes: true);
    }

    /// <summary>A DI scope = one request or job. Pass a tenant to act as that tenant.</summary>
    public AsyncServiceScope CreateScope(Guid? tenantId = null)
    {
        var scope = _services.CreateAsyncScope();
        if (tenantId is { } id)
        {
            scope.ServiceProvider.GetRequiredService<TenantContext>().SetTenant(id);
        }

        return scope;
    }

    /// <summary>Connected as the table owner: RLS does not apply. Only for migrations and test seeding.</summary>
    public AppDbContext CreateMigrationContext()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>();
        AppDbContextOptions.Configure(options, MigratorConnectionString);
        return new AppDbContext(options.Options, new TenantContext());
    }

    public async ValueTask DisposeAsync()
    {
        if (_services is not null)
            await _services.DisposeAsync();

        await _container.DisposeAsync();
    }

    private string ConnectionStringFor(string username, string password) =>
        $"Host={_container.Hostname};Port={_container.GetMappedPublicPort(5432)};"
        + $"Database=tenantrag;Username={username};Password={password}";

    /// <summary>Walks up from the test's bin folder to the repo root (where TenantRag.slnx lives).</summary>
    private static string InitScriptPath()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (
            directory is not null
            && !File.Exists(Path.Combine(directory.FullName, "TenantRag.slnx"))
        )
        {
            directory = directory.Parent;
        }

        if (directory is null)
            throw new InvalidOperationException("Repo root (TenantRag.slnx) not found.");

        return Path.Combine(directory.FullName, "deploy", "postgres", "init", "01-roles.sh");
    }
}
