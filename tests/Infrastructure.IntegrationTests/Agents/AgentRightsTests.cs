using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using TenantRag.Domain.Agents;
using TenantRag.Domain.Audit;
using TenantRag.Domain.Deals;
using TenantRag.Domain.Tenants;
using TenantRag.Domain.Users;
using TenantRag.Infrastructure.IntegrationTests.Fixtures;
using TenantRag.Infrastructure.Persistence;

namespace TenantRag.Infrastructure.IntegrationTests.Agents;

/// <summary>
/// What each database role may do (POC 2, 05 §3). The model runs in the Worker, as app_user: whatever
/// it is talked into, the database does not let it write a decision or change the log.
/// </summary>
public sealed class AgentRightsTests(PostgresFixture db)
    : IClassFixture<PostgresFixture>,
        IAsyncLifetime
{
    private static readonly DateTimeOffset Now = new(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);

    private Tenant _tenant = null!;
    private Deal _deal = null!;
    private AgentRun _run = null!;
    private Approval _approval = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>A deal in review, with an approved proposal that waits to be written.</summary>
    public async ValueTask InitializeAsync()
    {
        _tenant = Tenant.Create("Acme", $"acme-{Guid.CreateVersion7():N}", 10m, Now);
        var analyst = NewUser(UserRole.TenantUser);
        var reviewer = NewUser(UserRole.TenantReviewer);
        _deal = Deal.Create(
            _tenant.Id,
            analyst.Id,
            "CF-4092",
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
        _deal.StartReview();
        _run = AgentRun.Queue(_tenant.Id, _deal.Id, analyst.Id, "dd.v1", "{}", Now);
        _run.TryTakeLease("worker-1", Now, TimeSpan.FromMinutes(1));
        _approval = Approval.Request(
            _tenant.Id,
            _run.Id,
            1,
            Proposal.Decline,
            Severity.High,
            "{}",
            Now,
            Now.AddDays(7)
        );
        _approval.Approve(_run, reviewer.Id, "Agreed", Now);

        await using var migrator = db.CreateMigrationContext();
        migrator.AddRange(_tenant, analyst, reviewer, _deal, _run, _approval);
        await migrator.SaveChangesAsync(Ct);
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    private User NewUser(UserRole role) =>
        User.Create(_tenant.Id, $"{Guid.CreateVersion7():N}@acme.test", "hash", "Test", role, Now);

    [Fact]
    public async Task Mcp_app_has_exactly_the_rights_its_tools_need()
    {
        // Every right on every table and column. A new one has to be added here on purpose.
        string[] expected =
        [
            "agent_runs: SELECT, UPDATE (tool_calls)",
            "agent_steps: SELECT, UPDATE (tool_calls)",
            "approvals: SELECT",
            "audit_entries: INSERT",
            "chunks: SELECT",
            "deal_decisions: INSERT, SELECT",
            "deal_documents: SELECT",
            "deals: SELECT, UPDATE (status)",
            "documents: SELECT",
            "llm_calls: INSERT",
            "property_sales: SELECT",
            "tenant_api_keys: SELECT",
            "tenants: SELECT",
            "users: SELECT (id), SELECT (role), SELECT (tenant_id)",
        ];

        Assert.Equal(expected, await RightsAsync("mcp_app"));
    }

    [Fact]
    public async Task App_user_reads_decisions_and_only_adds_to_the_log()
    {
        var rights = await RightsAsync("app_user");

        Assert.Contains("deal_decisions: SELECT", rights);
        Assert.Contains("audit_entries: INSERT, SELECT", rights);
        // The proposal and its payload stay as they were when the reviewer saw them.
        Assert.Contains(
            "approvals: INSERT, SELECT, UPDATE (decided_at), UPDATE (decided_by), "
                + "UPDATE (edits), UPDATE (reason), UPDATE (status)",
            rights
        );
    }

    [Fact]
    public async Task The_mcp_server_can_carry_out_an_approved_decision()
    {
        await using (var scope = db.CreateMcpScope(_tenant.Id))
        {
            var context = Context(scope);
            var run = await context.AgentRuns.SingleAsync(Ct);
            var approval = await context.Approvals.SingleAsync(Ct);
            var role = await context
                .Users.Where(u => u.Id == approval.DecidedBy)
                .Select(u => u.Role)
                .SingleAsync(Ct);
            Assert.Equal(UserRole.TenantReviewer, role);

            context.DealDecisions.Add(DealDecision.Record(run, approval, Now));
            (await context.Deals.SingleAsync(Ct)).MarkDecided();
            context.AuditEntries.Add(
                AuditEntry.Create(
                    _tenant.Id,
                    AuditActorType.System,
                    null,
                    AuditAction.DecisionExecuted,
                    Now,
                    _deal.Id
                )
            );
            await context.SaveChangesAsync(Ct);
            await context.AgentRuns.ExecuteUpdateAsync(
                s => s.SetProperty(r => r.ToolCalls, r => r.ToolCalls + 1),
                Ct
            );
        }

        await using var asApp = db.CreateScope(_tenant.Id); // and the Api can show it
        Assert.Equal(_approval.Id, (await Context(asApp).DealDecisions.SingleAsync(Ct)).ApprovalId);
        Assert.Equal(DealStatus.Decided, (await Context(asApp).Deals.SingleAsync(Ct)).Status);
        Assert.Equal(1, (await Context(asApp).AgentRuns.SingleAsync(Ct)).ToolCalls);
        Assert.Single(await Context(asApp).AuditEntries.ToListAsync(Ct));
    }

    [Theory]
    [InlineData("INSERT INTO deal_decisions DEFAULT VALUES")]
    [InlineData("UPDATE deal_decisions SET decision = 'ApproveLoan'")]
    [InlineData("DELETE FROM deal_decisions")]
    [InlineData("UPDATE audit_entries SET data = NULL")]
    [InlineData("DELETE FROM audit_entries")]
    [InlineData("TRUNCATE audit_entries")]
    [InlineData("UPDATE approvals SET payload = NULL")]
    [InlineData("SET ROLE mcp_app")]
    public async Task App_user_is_refused(string sql)
    {
        await using var scope = db.CreateScope(_tenant.Id);
        await RefusedAsync(scope, sql);
    }

    [Theory]
    [InlineData("UPDATE approvals SET status = 'Approved'")]
    [InlineData("UPDATE deals SET loan_amount = 1")]
    [InlineData("UPDATE agent_runs SET status = 'Running'")]
    [InlineData("UPDATE deal_decisions SET decision = 'ApproveLoan'")]
    [InlineData("SELECT data FROM audit_entries")]
    [InlineData("SELECT password_hash FROM users")]
    [InlineData("SELECT * FROM auth_find_user('admin@acme.test')")]
    [InlineData("SELECT * FROM hangfire.job")]
    [InlineData("CREATE TABLE notes (id int)")]
    [InlineData("SET ROLE app_user")]
    [InlineData("ALTER ROLE mcp_app BYPASSRLS")]
    public async Task Mcp_app_is_refused(string sql)
    {
        await using var scope = db.CreateMcpScope(_tenant.Id);
        await RefusedAsync(scope, sql);
    }

    [Fact]
    public async Task Mcp_app_stays_inside_its_tenant()
    {
        var other = Tenant.Create("Globex", $"globex-{Guid.CreateVersion7():N}", 10m, Now);
        await using (var migrator = db.CreateMigrationContext())
        {
            migrator.Add(other);
            await migrator.SaveChangesAsync(Ct);
        }

        await using var scope = db.CreateMcpScope(other.Id);
        var context = Context(scope);
        Assert.Empty(
            await context.Deals.IgnoreQueryFilters([AppDbContext.TenantFilter]).ToListAsync(Ct)
        );
        Assert.Empty(
            await context.Approvals.IgnoreQueryFilters([AppDbContext.TenantFilter]).ToListAsync(Ct)
        );

        context.DealDecisions.Add(DealDecision.Record(_run, _approval, Now)); // Acme's
        var error = await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync(Ct));
        Assert.Equal(
            PostgresErrorCodes.InsufficientPrivilege,
            Assert.IsType<PostgresException>(error.InnerException).SqlState
        );
    }

    private static AppDbContext Context(AsyncServiceScope scope) =>
        scope.ServiceProvider.GetRequiredService<AppDbContext>();

    private static async Task RefusedAsync(AsyncServiceScope scope, string sql)
    {
        var error = await Assert.ThrowsAsync<PostgresException>(() =>
            Context(scope).Database.ExecuteSqlRawAsync(sql, Ct)
        );
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, error.SqlState);
    }

    /// <summary>
    /// One line per table, like "deals: SELECT, UPDATE (status)". A right on the whole table is not
    /// repeated for its columns.
    /// </summary>
    private async Task<List<string>> RightsAsync(string role)
    {
        await using var migrator = db.CreateMigrationContext();
        return await migrator
            .Database.SqlQuery<string>(
                $"""
                WITH tables AS (
                    SELECT c.oid, c.relname::text AS name
                    FROM pg_class c
                    WHERE c.relnamespace = 'public'::regnamespace AND c.relkind IN ('r', 'v', 'm')
                ),
                rights AS (
                    SELECT t.oid, t.name, p.name AS privilege, p.per_column,
                           has_table_privilege({role}, t.oid, p.name) AS whole
                    FROM tables t
                    CROSS JOIN (VALUES
                        ('SELECT', true), ('INSERT', true), ('UPDATE', true), ('REFERENCES', true),
                        ('DELETE', false), ('TRUNCATE', false), ('TRIGGER', false)
                    ) AS p(name, per_column)
                ),
                granted AS (
                    SELECT name, privilege AS granted FROM rights WHERE whole
                    UNION ALL
                    SELECT r.name, r.privilege || ' (' || a.attname || ')'
                    FROM rights r
                    JOIN pg_attribute a ON a.attrelid = r.oid AND a.attnum > 0 AND NOT a.attisdropped
                    WHERE r.per_column AND NOT r.whole
                      AND has_column_privilege({role}, r.oid, a.attnum, r.privilege)
                )
                SELECT name || ': ' || string_agg(granted, ', ' ORDER BY granted COLLATE "C") AS "Value"
                FROM granted
                GROUP BY name
                ORDER BY name COLLATE "C"
                """
            )
            .ToListAsync(Ct);
    }
}
