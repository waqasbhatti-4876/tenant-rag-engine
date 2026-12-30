using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using ModelContextProtocol.Protocol;
using TenantRag.Application.Agents;
using TenantRag.Domain.Agents;
using TenantRag.Domain.Audit;
using TenantRag.Domain.Deals;

namespace TenantRag.McpServer.IntegrationTests;

/// <summary>
/// The second layer of the approval gate (05 §4). It has to hold on its own, so most tests spoil the
/// rows directly in the database, as a bug in the Api or the Worker would.
/// </summary>
public sealed class ExecuteDecisionTests(McpFactory server) : IClassFixture<McpFactory>
{
    private const string Payload = """{"loan": 2500000}""";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>A run that goes on after its reviewer approved.</summary>
    private async Task<(Scene Scene, Guid ApprovalId)> SeedApprovedAsync()
    {
        var scene = await server.SeedAsync();
        return (scene, await ApproveAsync(scene, scene.RunId));
    }

    private Task<Guid> ApproveAsync(Scene scene, Guid runId) =>
        server.DatabaseAsync(async db =>
        {
            var now = DateTimeOffset.UtcNow;
            var run = await db.AgentRuns.IgnoreQueryFilters().SingleAsync(r => r.Id == runId, Ct);
            var approval = Approval.Request(
                scene.TenantId,
                runId,
                1,
                Proposal.Decline,
                Severity.High,
                Payload,
                now,
                now.AddDays(7)
            );
            approval.Approve(run, scene.ReviewerId, "Agreed", now);
            db.Add(approval);
            await db.SaveChangesAsync(Ct);
            return approval.Id;
        });

    private async Task<(Guid? DecisionId, string? Refused)> ExecuteAsync(
        RunIdentity identity,
        Guid approvalId
    )
    {
        await using var client = await server.ConnectAsync(McpFactory.Token(identity));
        var result = await client.CallToolAsync(
            ToolNames.ExecuteDecision,
            new Dictionary<string, object?> { ["approvalId"] = approvalId },
            cancellationToken: Ct
        );

        var text = Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text;
        Assert.False(result.IsError == true, text);
        using var json = JsonDocument.Parse(text);
        var id = json.RootElement.GetProperty("decisionId");
        return (
            id.ValueKind == JsonValueKind.Null ? null : id.GetGuid(),
            json.RootElement.GetProperty("refused").GetString()
        );
    }

    private Task<List<DealDecision>> DecisionsAsync(Scene scene) =>
        server.DatabaseAsync(db =>
            db.DealDecisions.IgnoreQueryFilters()
                .Where(d => d.TenantId == scene.TenantId)
                .ToListAsync(Ct)
        );

    private Task<DealStatus> DealStatusAsync(Scene scene) =>
        server.DatabaseAsync(db =>
            db.Deals.IgnoreQueryFilters()
                .Where(d => d.Id == scene.DealId)
                .Select(d => d.Status)
                .SingleAsync(Ct)
        );

    // ---- Written, once ----

    [Fact]
    public async Task An_approved_decision_is_written_as_the_reviewer_saw_it()
    {
        var (scene, approvalId) = await SeedApprovedAsync();

        var (decisionId, refused) = await ExecuteAsync(scene.AsExecutor(), approvalId);

        Assert.Null(refused);
        var decision = Assert.Single(await DecisionsAsync(scene));
        Assert.Equal(decisionId, decision.Id);
        Assert.Equal(Proposal.Decline, decision.Decision);
        Assert.Equal(Payload, decision.Payload);
        Assert.Equal(
            (scene.DealId, scene.RunId, approvalId, scene.ReviewerId),
            (decision.DealId, decision.RunId, decision.ApprovalId, decision.ApprovedBy)
        );
        Assert.Equal(DealStatus.Decided, await DealStatusAsync(scene));

        var entry = Assert.Single(await server.AuditAsync(scene));
        Assert.Equal(AuditAction.DecisionExecuted, entry.Action);
        Assert.Equal(
            (scene.DealId, scene.RunId, approvalId),
            (entry.DealId!.Value, entry.RunId!.Value, entry.ApprovalId!.Value)
        );
    }

    [Fact]
    public async Task Calling_it_again_returns_the_same_decision()
    {
        var (scene, approvalId) = await SeedApprovedAsync();

        var first = await ExecuteAsync(scene.AsExecutor(), approvalId);
        var again = await ExecuteAsync(scene.AsExecutor(), approvalId);

        Assert.NotNull(first.DecisionId);
        Assert.Equal(first, again);
        Assert.Single(await DecisionsAsync(scene));
        Assert.Single(await server.AuditAsync(scene));
    }

    [Fact]
    public async Task Calls_at_the_same_moment_write_one_decision()
    {
        var (scene, approvalId) = await SeedApprovedAsync();

        var results = await Task.WhenAll(
            Enumerable.Range(0, 8).Select(_ => ExecuteAsync(scene.AsExecutor(), approvalId))
        );

        var decision = Assert.Single(await DecisionsAsync(scene));
        Assert.All(results, result => Assert.Equal((decision.Id, null), result));
        Assert.Single(await server.AuditAsync(scene));
    }

    [Fact]
    public async Task It_works_when_the_agents_used_all_their_calls()
    {
        var (scene, approvalId) = await SeedApprovedAsync();
        await SpoilAsync(
            scene,
            approvalId,
            "UPDATE agent_runs SET tool_calls = 99 WHERE id = :run"
        );

        Assert.NotNull((await ExecuteAsync(scene.AsExecutor(), approvalId)).DecisionId);
    }

    // ---- Refused ----

    [Theory]
    [InlineData(
        "UPDATE approvals SET status = 'Pending', decided_by = NULL, decided_at = NULL WHERE id = :approval",
        "is Pending"
    )]
    [InlineData("UPDATE approvals SET status = 'Rejected' WHERE id = :approval", "is Rejected")]
    [InlineData("UPDATE approvals SET status = 'Edited' WHERE id = :approval", "is Edited")]
    [InlineData("UPDATE approvals SET status = 'Expired' WHERE id = :approval", "is Expired")]
    [InlineData("UPDATE approvals SET status = 'Cancelled' WHERE id = :approval", "is Cancelled")]
    [InlineData(
        "UPDATE approvals SET decided_at = expires_at WHERE id = :approval",
        "decided too late"
    )]
    [InlineData(
        """
        INSERT INTO approvals (id, tenant_id, run_id, revision, proposal, risk_level, payload, status, created_at, expires_at)
        SELECT uuidv7(), tenant_id, run_id, 2, proposal, risk_level, payload, 'Pending', created_at, expires_at
        FROM approvals WHERE id = :approval
        """,
        "replaced by a newer revision"
    )]
    [InlineData("UPDATE agent_runs SET status = 'Cancelled' WHERE id = :run", "is Cancelled")]
    [InlineData(
        "UPDATE agent_runs SET started_by = :reviewer WHERE id = :run",
        "approved by the person who started it"
    )]
    [InlineData(
        "UPDATE users SET role = 'TenantUser' WHERE id = :reviewer",
        "may no longer decide"
    )]
    [InlineData("UPDATE deals SET status = 'Draft' WHERE id = :deal", "cannot move from Draft")]
    public async Task Anything_that_is_not_right_is_refused(string spoil, string reason)
    {
        var (scene, approvalId) = await SeedApprovedAsync();
        await SpoilAsync(scene, approvalId, spoil);

        await RefusedAsync(scene, scene.AsExecutor(), approvalId, reason);
    }

    [Fact]
    public async Task The_token_has_to_be_for_the_person_who_approved()
    {
        var (scene, approvalId) = await SeedApprovedAsync();
        var someoneElse = scene.AsExecutor() with { UserId = Guid.CreateVersion7() };

        await RefusedAsync(scene, someoneElse, approvalId, "given by someone else");
    }

    [Fact]
    public async Task An_approval_of_another_run_or_tenant_does_not_count()
    {
        var scene = await server.SeedAsync();
        var (_, ofAnotherTenant) = await SeedApprovedAsync();
        var earlierRun = AgentRun.Queue(
            scene.TenantId,
            scene.DealId,
            scene.AnalystId,
            "dd.v1",
            "{}",
            DateTimeOffset.UtcNow
        );
        earlierRun.Cancel(DateTimeOffset.UtcNow);
        await server.DatabaseAsync(db =>
        {
            db.Add(earlierRun);
            return db.SaveChangesAsync(Ct);
        });
        var ofAnotherRun = await ApproveAsync(scene, earlierRun.Id);

        await RefusedAsync(scene, scene.AsExecutor(), ofAnotherTenant, "has no approval");
        await RefusedAsync(scene, scene.AsExecutor(), ofAnotherRun, "has no approval");
        await RefusedAsync(scene, scene.AsExecutor(), Guid.CreateVersion7(), "has no approval");
    }

    /// <summary>Refused, nothing changed, and the attempt is in the audit log.</summary>
    private async Task RefusedAsync(
        Scene scene,
        RunIdentity identity,
        Guid approvalId,
        string reason
    )
    {
        var dealBefore = await DealStatusAsync(scene);

        var (decisionId, refused) = await ExecuteAsync(identity, approvalId);

        Assert.Null(decisionId);
        Assert.Contains(reason, refused);
        Assert.Empty(await DecisionsAsync(scene));
        Assert.Equal(dealBefore, await DealStatusAsync(scene));
        var entry = Assert.Single(await server.AuditAsync(scene), entry =>
            entry.ApprovalId == approvalId
        );
        Assert.Equal(AuditAction.ToolDenied, entry.Action);
        Assert.Contains(reason, entry.Data);
    }

    private Task<int> SpoilAsync(Scene scene, Guid approvalId, string sql)
    {
        var statement = sql.Replace(":approval", $"'{approvalId}'")
            .Replace(":run", $"'{scene.RunId}'")
            .Replace(":deal", $"'{scene.DealId}'")
            .Replace(":reviewer", $"'{scene.ReviewerId}'");
        return server.DatabaseAsync(async db =>
        {
            var changed = await db.Database.ExecuteSqlRawAsync(statement, Ct);
            Assert.Equal(1, changed);
            return changed;
        });
    }
}
