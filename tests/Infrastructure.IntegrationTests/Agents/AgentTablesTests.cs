using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using TenantRag.Domain.Agents;
using TenantRag.Domain.Audit;
using TenantRag.Domain.Chunks;
using TenantRag.Domain.Deals;
using TenantRag.Domain.Documents;
using TenantRag.Domain.Tenants;
using TenantRag.Domain.Usage;
using TenantRag.Domain.Users;
using TenantRag.Infrastructure.Agents;
using TenantRag.Infrastructure.IntegrationTests.Fixtures;
using TenantRag.Infrastructure.Persistence;

namespace TenantRag.Infrastructure.IntegrationTests.Agents;

/// <summary>What the due diligence tables keep, and what the database itself refuses.</summary>
public sealed class AgentTablesTests(PostgresFixture db)
    : IClassFixture<PostgresFixture>,
        IAsyncLifetime
{
    private static readonly DateTimeOffset Now = new(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan Minute = TimeSpan.FromMinutes(1);

    private static readonly DealDetails Details = new(
        "Harbour Court",
        "Harbour Holdings",
        PropertyType.Office,
        "Rotterdam",
        1_200.50m,
        3_100_000m,
        2_500_000m,
        -1_000.25m,
        "USD",
        0.06525m,
        25
    );

    private Tenant _tenant = null!;
    private User _analyst = null!;
    private User _reviewer = null!;
    private Deal _deal = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>Every test gets its own tenant, two people and a deal.</summary>
    public async ValueTask InitializeAsync()
    {
        _tenant = Tenant.Create("Acme", $"acme-{Guid.CreateVersion7():N}", 10m, Now);
        _analyst = NewUser("Alice");
        _reviewer = NewUser("Rita");
        _deal = Deal.Create(_tenant.Id, _analyst.Id, "CF-4092", Details, Now);

        await using var migrator = db.CreateMigrationContext();
        migrator.AddRange(_tenant, _analyst, _reviewer, _deal);
        await migrator.SaveChangesAsync(Ct);
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    private User NewUser(string name) =>
        User.Create(
            _tenant.Id,
            $"{name}-{Guid.CreateVersion7():N}@acme.test",
            "hash",
            name,
            UserRole.TenantUser,
            Now
        );

    private AgentRun NewRun() =>
        AgentRun.Queue(_tenant.Id, _deal.Id, _analyst.Id, "dd.v1", """{"loan": 1}""", Now);

    private Approval NewApproval(AgentRun run, int revision = 1) =>
        Approval.Request(
            _tenant.Id,
            run.Id,
            revision,
            Proposal.Decline,
            Severity.High,
            """{"ltv": 0.84}""",
            Now,
            Now.AddDays(7)
        );

    // ---- What is kept ----

    [Fact]
    public async Task Everything_a_run_produces_comes_back_as_it_was_saved()
    {
        var document = Document.Create(_tenant.Id, _analyst.Id, "kyc.pdf", "abc", 100, Now);
        var link = DealDocument.Link(_tenant.Id, _deal.Id, document.Id, DealDocumentKind.Kyc);
        var sale = PropertySale.Create(
            _tenant.Id,
            "Rotterdam",
            PropertyType.Office,
            1_000.5m,
            2_600_000m,
            "USD",
            new DateOnly(2025, 6, 1),
            "1 Quay Street"
        );
        var run = NewRun();
        run.TryTakeLease("worker-1", Now, Minute);
        var step = AgentStep.Start(_tenant.Id, run.Id, "compliance", "compliance.v1", Now);
        step.Complete("""{"signed": false}""", Now.AddSeconds(2));
        var agentEvent = AgentEvent.Create(
            _tenant.Id,
            run.Id,
            1,
            "compliance",
            AgentEventType.ToolCalled,
            "search",
            null,
            Now
        );
        var finding = Finding.Create(
            _tenant.Id,
            run.Id,
            1,
            "LTV_LIMIT",
            CheckOutcome.Fail,
            Severity.High,
            "LTV above limit",
            "83.9%, the limit is 80%.",
            source: null
        );
        var approval = NewApproval(run);
        approval.Approve(run, _reviewer.Id, "Agreed", Now);
        var decision = DealDecision.Record(run, approval, Now);
        var audit = AuditEntry.Create(
            _tenant.Id,
            AuditActorType.User,
            _reviewer.Id,
            AuditAction.ProposalApproved,
            Now,
            _deal.Id
        );
        await SaveAsync(document, link, sale, run, step, agentEvent, finding, approval, audit);
        await SaveAsync(decision);

        await using var scope = db.CreateScope(_tenant.Id);
        var context = Context(scope);

        Assert.Equivalent(_deal, await context.Deals.SingleAsync(Ct), strict: true);
        Assert.Equivalent(link, await context.DealDocuments.SingleAsync(Ct), strict: true);
        Assert.Equivalent(sale, await context.PropertySales.SingleAsync(Ct), strict: true);
        Assert.Equivalent(run, await context.AgentRuns.SingleAsync(Ct), strict: true);
        Assert.Equivalent(step, await context.AgentSteps.SingleAsync(Ct), strict: true);
        Assert.Equivalent(agentEvent, await context.AgentEvents.SingleAsync(Ct), strict: true);
        Assert.Equivalent(finding, await context.Findings.SingleAsync(Ct), strict: true);
        Assert.Equivalent(approval, await context.Approvals.SingleAsync(Ct), strict: true);
        Assert.Equivalent(decision, await context.DealDecisions.SingleAsync(Ct), strict: true);
        Assert.Equivalent(audit, await context.AuditEntries.SingleAsync(Ct), strict: true);
    }

    [Fact]
    public async Task Checkpoints_come_back_in_order_and_letter_for_letter()
    {
        // jsonb would put "a" before "$type" and remove the spaces.
        const string state = """{ "b": 1,  "$type": "x", "a": 2 }""";
        var run = NewRun();
        var first = WorkflowCheckpoint.Create(_tenant.Id, run.Id, null, state, Now);
        var second = WorkflowCheckpoint.Create(_tenant.Id, run.Id, first.Id, state, Now);
        await SaveAsync(run, first);
        await SaveAsync(second); // same time: only the ordinal tells them apart

        await using var scope = db.CreateScope(_tenant.Id);
        var saved = await Context(scope)
            .WorkflowCheckpoints.Where(c => c.RunId == run.Id)
            .OrderBy(c => c.Ordinal)
            .ToListAsync(Ct);

        Assert.Equal([first.Id, second.Id], saved.Select(c => c.Id));
        Assert.True(saved[0].Ordinal < saved[1].Ordinal);
        Assert.Equal(first.Id, saved[1].ParentId);
        Assert.All(saved, c => Assert.Equal(state, c.State));
    }

    [Fact]
    public async Task A_restarted_step_gets_its_tool_calls_back_but_the_run_does_not()
    {
        var run = NewRun();
        var step = AgentStep.Start(_tenant.Id, run.Id, "income", "income.v1", Now);
        await SaveAsync(run, step);

        await using (var counting = db.CreateScope(_tenant.Id)) // as the MCP server will count
        {
            await Context(counting)
                .AgentSteps.ExecuteUpdateAsync(s => s.SetProperty(x => x.ToolCalls, 6), Ct);
            await Context(counting)
                .AgentRuns.ExecuteUpdateAsync(s => s.SetProperty(x => x.ToolCalls, 6), Ct);
        }
        await ChangeAsync(async context =>
            (await context.AgentSteps.SingleAsync(Ct)).Restart("income.v1", Now)
        );

        await using var scope = db.CreateScope(_tenant.Id);
        Assert.Equal(0, (await Context(scope).AgentSteps.SingleAsync(Ct)).ToolCalls);
        Assert.Equal(6, (await Context(scope).AgentRuns.SingleAsync(Ct)).ToolCalls);
    }

    // ---- What the database refuses ----

    [Fact]
    public async Task A_deal_has_one_active_run()
    {
        var first = NewRun();
        await SaveAsync(first);

        await ChangeAsync(async context =>
            (await context.AgentRuns.SingleAsync(Ct)).TryTakeLease("w", Now, Minute)
        );
        await RefusedAsync(PostgresErrorCodes.UniqueViolation, NewRun()); // first is Running
        await ChangeAsync(async context =>
        {
            var run = await context.AgentRuns.SingleAsync(Ct);
            run.Pause(run.LeaseVersion);
        });
        await RefusedAsync(PostgresErrorCodes.UniqueViolation, NewRun()); // first is waiting
        await ChangeAsync(async context => (await context.AgentRuns.SingleAsync(Ct)).Resume(Now));
        await RefusedAsync(PostgresErrorCodes.UniqueViolation, NewRun()); // first is Queued

        await ChangeAsync(async context => (await context.AgentRuns.SingleAsync(Ct)).Cancel(Now));
        await SaveAsync(NewRun()); // now there is room for another
    }

    [Fact]
    public async Task The_same_thing_is_never_saved_twice()
    {
        var run = NewRun();
        run.TryTakeLease("w", Now, Minute);
        var document = Document.Create(_tenant.Id, _analyst.Id, "kyc.pdf", "abc", 100, Now);
        var approval = NewApproval(run);
        approval.Approve(run, _reviewer.Id, "Agreed", Now);

        // Each of these makes a new row with a new ID for the same thing.
        Func<object>[] things =
        [
            () => Deal.Create(_tenant.Id, _analyst.Id, "cf-1", Details, Now),
            () => DealDocument.Link(_tenant.Id, _deal.Id, document.Id, DealDocumentKind.Kyc),
            () => AgentStep.Start(_tenant.Id, run.Id, "planner", null, Now),
            () =>
                AgentEvent.Create(
                    _tenant.Id,
                    run.Id,
                    1,
                    null,
                    AgentEventType.Paused,
                    "Paused",
                    null,
                    Now
                ),
            () =>
                Finding.Create(
                    _tenant.Id,
                    run.Id,
                    1,
                    "LTV_LIMIT",
                    CheckOutcome.Pass,
                    Severity.Info,
                    "LTV",
                    "ok",
                    null
                ),
            () => NewApproval(run, revision: 2),
            () => DealDecision.Record(run, approval, Now),
        ];
        await SaveAsync(run, document, approval);

        foreach (var make in things)
        {
            await SaveAsync(make());
            await RefusedAsync(PostgresErrorCodes.UniqueViolation, make());
        }
    }

    [Fact]
    public async Task Of_a_cancel_and_a_pause_at_the_same_moment_one_wins()
    {
        var run = NewRun();
        var lease = run.TryTakeLease("w", Now, Minute)!.Value;
        await SaveAsync(run);

        await SecondLosesAsync(
            async context => (await context.AgentRuns.SingleAsync(Ct)).Cancel(Now),
            async context => (await context.AgentRuns.SingleAsync(Ct)).Pause(lease)
        );

        await using var scope = db.CreateScope(_tenant.Id);
        var saved = await Context(scope).AgentRuns.SingleAsync(Ct);
        Assert.Equal(AgentRunStatus.Cancelled, saved.Status);
    }

    [Fact]
    public async Task Of_two_workers_that_take_the_same_run_one_gets_it()
    {
        await SaveAsync(NewRun());

        await SecondLosesAsync(
            async context =>
                (await context.AgentRuns.SingleAsync(Ct)).TryTakeLease("worker-1", Now, Minute),
            async context =>
                (await context.AgentRuns.SingleAsync(Ct)).TryTakeLease("worker-2", Now, Minute)
        );

        await using var scope = db.CreateScope(_tenant.Id);
        Assert.Equal("worker-1", (await Context(scope).AgentRuns.SingleAsync(Ct)).LeaseOwner);
    }

    [Fact]
    public async Task Of_two_reviewers_at_the_same_moment_one_wins()
    {
        var run = NewRun();
        await SaveAsync(run, NewApproval(run));

        await SecondLosesAsync(
            async context =>
                (await context.Approvals.SingleAsync(Ct)).Reject(run, _reviewer.Id, "No", Now),
            async context =>
                (await context.Approvals.SingleAsync(Ct)).Approve(
                    run,
                    Guid.CreateVersion7(),
                    "Yes",
                    Now
                )
        );

        await using var scope = db.CreateScope(_tenant.Id);
        var saved = await Context(scope).Approvals.SingleAsync(Ct);
        Assert.Equal((ApprovalStatus.Rejected, "No"), (saved.Status, saved.Reason));
    }

    [Fact]
    public async Task A_run_cannot_start_with_figures_that_just_changed()
    {
        await SecondLosesAsync(
            async context =>
                (await context.Deals.SingleAsync(Ct)).Update(Details with { LoanAmount = 1m }),
            async context => (await context.Deals.SingleAsync(Ct)).StartReview()
        );

        await using var scope = db.CreateScope(_tenant.Id);
        var saved = await Context(scope).Deals.SingleAsync(Ct);
        Assert.Equal((DealStatus.Draft, 1m), (saved.Status, saved.LoanAmount));
    }

    // ---- Deleting ----

    [Fact]
    public async Task A_deleted_document_leaves_the_finding_and_its_quote()
    {
        var document = Document.Create(_tenant.Id, _analyst.Id, "kyc.pdf", "abc", 100, Now);
        var chunk = Chunk.CreateParent(_tenant.Id, document.Id, 0, null, "Sign here", 2, 4, 4, []);
        var run = NewRun();
        var finding = Finding.Create(
            _tenant.Id,
            run.Id,
            1,
            "KYC_SIGNATURE",
            CheckOutcome.Fail,
            Severity.High,
            "Not signed",
            "The line is empty.",
            new FindingSource(
                document.Id,
                chunk.Id,
                "Signature: ____",
                4,
                [new BoundingBox(4, 72, 600, 200, 14)]
            )
        );
        await SaveAsync(
            document,
            chunk,
            run,
            finding,
            DealDocument.Link(_tenant.Id, _deal.Id, document.Id, DealDocumentKind.Kyc)
        );

        await ChangeAsync(async context =>
            await context.Documents.Where(d => d.Id == document.Id).ExecuteDeleteAsync(Ct)
        );

        await using var scope = db.CreateScope(_tenant.Id);
        var saved = await Context(scope).Findings.SingleAsync(Ct);
        Assert.Equal((null, null), (saved.DocumentId, saved.ChunkId));
        Assert.Equal(("Signature: ____", 4), (saved.Quote, saved.Page));
        Assert.Equal(finding.BoundingBoxes, saved.BoundingBoxes);
        Assert.Empty(await Context(scope).DealDocuments.ToListAsync(Ct));
    }

    [Fact]
    public async Task A_deleted_run_takes_its_details_along_but_not_its_costs_or_the_log()
    {
        var run = NewRun();
        await SaveAsync(
            run,
            AgentStep.Start(_tenant.Id, run.Id, "planner", null, Now),
            WorkflowCheckpoint.Create(_tenant.Id, run.Id, null, "{}", Now),
            NewApproval(run),
            LlmCall.Create(
                _tenant.Id,
                LlmPurpose.Answer,
                "claude",
                1,
                1,
                0.5m,
                10,
                Now,
                runId: run.Id
            ),
            AuditEntry.Create(
                _tenant.Id,
                AuditActorType.System,
                null,
                AuditAction.RunStarted,
                Now,
                runId: run.Id
            )
        );

        await using var scope = db.CreateScope(_tenant.Id);
        var context = Context(scope);
        Assert.Equal(run.Id, (await context.LlmCalls.AsNoTracking().SingleAsync(Ct)).RunId);
        await Assert.ThrowsAsync<PostgresException>(() =>
            context.Deals.ExecuteDeleteAsync(Ct) // a deal with a history stays
        );
        await context.AgentRuns.ExecuteDeleteAsync(Ct);

        Assert.Empty(await context.AgentSteps.ToListAsync(Ct));
        Assert.Empty(await context.WorkflowCheckpoints.ToListAsync(Ct));
        Assert.Empty(await context.Approvals.ToListAsync(Ct));
        Assert.Null((await context.LlmCalls.SingleAsync(Ct)).RunId);
        Assert.Equal(run.Id, (await context.AuditEntries.SingleAsync(Ct)).RunId);
    }

    [Theory]
    [InlineData("DELETE FROM tenants WHERE id = {0}")]
    [InlineData("DELETE FROM deals WHERE tenant_id = {0}")]
    [InlineData("DELETE FROM agent_runs WHERE tenant_id = {0}")]
    [InlineData("DELETE FROM approvals WHERE tenant_id = {0}")]
    public async Task Nothing_can_be_deleted_from_under_a_decision(string sql)
    {
        var run = NewRun();
        run.TryTakeLease("w", Now, Minute);
        var approval = NewApproval(run);
        approval.Approve(run, _reviewer.Id, "Agreed", Now);
        await SaveAsync(run, approval);
        await SaveAsync(DealDecision.Record(run, approval, Now));

        await using var owner = db.CreateMigrationContext(); // even who owns the tables cannot
        var error = await Assert.ThrowsAsync<PostgresException>(() =>
            owner.Database.ExecuteSqlRawAsync(sql, [_tenant.Id], Ct)
        );

        // Restrict has its own code; a plain foreign key reports the other one.
        Assert.Contains(
            error.SqlState,
            new[] { PostgresErrorCodes.RestrictViolation, PostgresErrorCodes.ForeignKeyViolation }
        );
    }

    [Fact]
    public async Task The_log_survives_an_attempt_to_delete_the_tenant()
    {
        var tenant = Tenant.Create("Hooli", $"hooli-{Guid.CreateVersion7():N}", 10m, Now);
        await using (var migrator = db.CreateMigrationContext())
        {
            migrator.AddRange(
                tenant,
                AuditEntry.Create(
                    tenant.Id,
                    AuditActorType.System,
                    null,
                    AuditAction.RunFailed,
                    Now
                )
            );
            await migrator.SaveChangesAsync(Ct);
        }

        await using var scope = db.CreateScope(tenant.Id);
        await Assert.ThrowsAsync<PostgresException>(() =>
            Context(scope).Database.ExecuteSqlRawAsync("DELETE FROM tenants", Ct)
        );
        Assert.Single(await Context(scope).AuditEntries.ToListAsync(Ct));
    }

    // ---- Helpers. As app_user, under RLS. Only mcp_app may write a decision. ----

    private static AppDbContext Context(AsyncServiceScope scope) =>
        scope.ServiceProvider.GetRequiredService<AppDbContext>();

    private async Task SaveAsync(params object[] entities)
    {
        await using var scope = entities is [DealDecision]
            ? db.CreateMcpScope(_tenant.Id)
            : db.CreateScope(_tenant.Id);
        Context(scope).AddRange(entities);
        await Context(scope).SaveChangesAsync(Ct);
    }

    private async Task ChangeAsync(Func<AppDbContext, Task> change)
    {
        await using var scope = db.CreateScope(_tenant.Id);
        await change(Context(scope));
        await Context(scope).SaveChangesAsync(Ct);
    }

    private async Task RefusedAsync(string sqlState, object entity)
    {
        var error = await Assert.ThrowsAsync<DbUpdateException>(() => SaveAsync(entity));
        Assert.Equal(sqlState, Assert.IsType<PostgresException>(error.InnerException).SqlState);
    }

    /// <summary>Both read the row before either of them saves.</summary>
    private async Task SecondLosesAsync(
        Func<AppDbContext, Task> first,
        Func<AppDbContext, Task> second
    )
    {
        await using var firstScope = db.CreateScope(_tenant.Id);
        await using var secondScope = db.CreateScope(_tenant.Id);
        await first(Context(firstScope));
        await second(Context(secondScope));

        await Context(firstScope).SaveChangesAsync(Ct);
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() =>
            Context(secondScope).SaveChangesAsync(Ct)
        );
    }
}
