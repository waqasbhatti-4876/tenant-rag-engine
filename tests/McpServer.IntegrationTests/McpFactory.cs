using System.Net.Http.Headers;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using ModelContextProtocol.Client;
using TenantRag.Application.Agents;
using TenantRag.Domain.Agents;
using TenantRag.Domain.Audit;
using TenantRag.Domain.Deals;
using TenantRag.Domain.Documents;
using TenantRag.Domain.Tenants;
using TenantRag.Domain.Users;
using TenantRag.Infrastructure.Agents;
using TenantRag.Infrastructure.IntegrationTests.Fixtures;
using TenantRag.Infrastructure.Persistence;

namespace TenantRag.McpServer.IntegrationTests;

/// <summary>The real MCP server, running in memory, connected as mcp_app to a throwaway Postgres.</summary>
public sealed class McpFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    public const string SigningKey = "mcp-test-signing-key-0123456789abcdef";
    public const int CallsPerStep = 3;
    public const int CallsPerRun = 5;

    private static readonly DateTimeOffset Now = DateTimeOffset.UtcNow;

    private readonly PostgresFixture _database = new();

    public async ValueTask InitializeAsync() => await _database.InitializeAsync();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("ConnectionStrings:McpApp", _database.McpAppConnectionString);
        builder.UseSetting("Mcp:SigningKey", SigningKey);
        builder.UseSetting("ToolLimits:CallsPerStep", $"{CallsPerStep}");
        builder.UseSetting("ToolLimits:CallsPerRun", $"{CallsPerRun}");
        builder.UseSetting("OTEL_EXPORTER_OTLP_ENDPOINT", "");
    }

    /// <summary>A new tenant with two deals. The first has two documents and a run with its three agents at work.</summary>
    public async Task<Scene> SeedAsync(Action<AgentRun>? prepare = null)
    {
        var tenant = Tenant.Create("Acme", $"acme-{Guid.CreateVersion7():N}", 10m, Now);
        var analyst = NewUser(UserRole.TenantUser);
        var reviewer = NewUser(UserRole.TenantReviewer);
        var deal = NewDeal("CF-4092");
        deal.StartReview();
        var valuation = NewDocument("b-valuation.pdf");
        var kyc = NewDocument("a-kyc.pdf");
        var otherDeal = NewDeal("CF-1000");
        var otherDocument = NewDocument("other-deal.pdf");

        var run = AgentRun.Queue(tenant.Id, deal.Id, analyst.Id, "dd.v1", "{}", Now);
        run.TryTakeLease("worker-1", Now, TimeSpan.FromMinutes(1));
        prepare?.Invoke(run);
        string[] agents = [AgentNames.Valuation, AgentNames.Compliance, AgentNames.Income];

        await using var migrator = _database.CreateMigrationContext();
        migrator.AddRange(
            tenant,
            analyst,
            reviewer,
            deal,
            valuation,
            kyc,
            otherDeal,
            otherDocument,
            run
        );
        migrator.AddRange(
            DealDocument.Link(tenant.Id, deal.Id, valuation.Id, DealDocumentKind.Valuation),
            DealDocument.Link(tenant.Id, deal.Id, kyc.Id, DealDocumentKind.Kyc),
            DealDocument.Link(tenant.Id, otherDeal.Id, otherDocument.Id, DealDocumentKind.Kyc)
        );
        migrator.AddRange(
            agents.Select(agent => AgentStep.Start(tenant.Id, run.Id, agent, null, Now))
        );
        await migrator.SaveChangesAsync();

        return new Scene(tenant.Id, deal.Id, run.Id, analyst.Id, reviewer.Id);

        User NewUser(UserRole role) =>
            User.Create(
                tenant.Id,
                $"{Guid.CreateVersion7():N}@acme.test",
                "hash",
                "Test",
                role,
                Now
            );

        Deal NewDeal(string reference) =>
            Deal.Create(
                tenant.Id,
                analyst.Id,
                reference,
                new DealDetails(
                    "Harbour Court",
                    "Harbour Holdings",
                    PropertyType.Office,
                    "Rotterdam",
                    1_200m,
                    3_100_000m,
                    2_500_000m,
                    230_000m,
                    "USD",
                    0.065m,
                    25
                ),
                Now
            );

        Document NewDocument(string name) =>
            Document.Create(
                tenant.Id,
                analyst.Id,
                name,
                Guid.CreateVersion7().ToString("N"),
                100,
                Now
            );
    }

    /// <summary>A token as the Worker makes it.</summary>
    public static string Token(
        RunIdentity identity,
        string key = SigningKey,
        TimeSpan age = default
    ) =>
        new RunTokens(
            Options.Create(new RunTokenOptions { SigningKey = key }),
            new ShiftedClock(-age)
        ).Issue(identity);

    /// <summary>A real MCP client, as the Worker will have it.</summary>
    public async Task<McpClient> ConnectAsync(string token)
    {
        var http = CreateClient();
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return await McpClient.CreateAsync(
            new HttpClientTransport(
                new HttpClientTransportOptions
                {
                    Endpoint = new Uri(http.BaseAddress!, "/mcp"),
                    TransportMode = HttpTransportMode.StreamableHttp,
                },
                http,
                ownsHttpClient: true
            ),
            cancellationToken: TestContext.Current.CancellationToken
        );
    }

    /// <summary>
    /// Straight to the database as the migrator: RLS does not apply, but EF's tenant filter does, so
    /// start each query with IgnoreQueryFilters().
    /// </summary>
    public async Task<T> DatabaseAsync<T>(Func<AppDbContext, Task<T>> action)
    {
        await using var migrator = _database.CreateMigrationContext();
        return await action(migrator);
    }

    /// <summary>The counts of the run and of one step.</summary>
    public async Task<(int Run, int Step)> CallsAsync(Scene scene, string agent)
    {
        await using var migrator = _database.CreateMigrationContext();
        var run = await migrator
            .AgentRuns.IgnoreQueryFilters()
            .SingleAsync(r => r.Id == scene.RunId);
        var step = await migrator
            .AgentSteps.IgnoreQueryFilters()
            .SingleAsync(s => s.RunId == scene.RunId && s.StepKey == agent);
        return (run.ToolCalls, step.ToolCalls);
    }

    public async Task<List<AuditEntry>> AuditAsync(Scene scene)
    {
        await using var migrator = _database.CreateMigrationContext();
        return await migrator
            .AuditEntries.IgnoreQueryFilters()
            .Where(a => a.TenantId == scene.TenantId)
            .ToListAsync();
    }

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        await _database.DisposeAsync();
    }

    private sealed class ShiftedClock(TimeSpan shift) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => base.GetUtcNow() + shift;
    }
}

public sealed record Scene(Guid TenantId, Guid DealId, Guid RunId, Guid AnalystId, Guid ReviewerId)
{
    public RunIdentity As(string agent, UserRole role = UserRole.TenantUser) =>
        new(TenantId, RunId, DealId, AnalystId, role, agent);

    /// <summary>The Worker, after this scene's reviewer approved.</summary>
    public RunIdentity AsExecutor() =>
        As(AgentNames.Executor, UserRole.TenantReviewer) with
        {
            UserId = ReviewerId,
        };
}
