using System.ComponentModel;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using ModelContextProtocol.Server;
using TenantRag.Application.Agents;
using TenantRag.Domain.Agents;
using TenantRag.Domain.Audit;
using TenantRag.Domain.Common;
using TenantRag.Domain.Users;
using TenantRag.Infrastructure.Persistence;

namespace TenantRag.McpServer.Tools;

/// <summary>
/// The only tool that changes something. The Worker calls it after a person approved; no model gets it.
/// It believes nobody: everything is read again from the database (05 §4).
/// </summary>
[McpServerToolType]
public sealed class DecisionTools(AppDbContext db, RunIdentity identity, TimeProvider timeProvider)
{
    [McpServerTool(Name = ToolNames.ExecuteDecision, Idempotent = true, OpenWorld = false)]
    [Authorize(Policy = ToolNames.ExecuteDecision)]
    [Description("Writes an approved decision. Calling it again returns the same decision.")]
    public async Task<DecisionOutcome> ExecuteDecisionAsync(Guid approvalId, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);

        // The lock makes a second call wait until the first is done, and then find its decision.
        // Nobody can cancel the run in the meantime either.
        var run = await db
            .AgentRuns.FromSql($"SELECT * FROM agent_runs WHERE id = {identity.RunId} FOR UPDATE")
            .AsNoTracking()
            .SingleOrDefaultAsync(r => r.DealId == identity.DealId, ct);

        var written = await db
            .DealDecisions.Where(d => d.ApprovalId == approvalId && d.RunId == identity.RunId)
            .Select(d => (Guid?)d.Id)
            .SingleOrDefaultAsync(ct);
        if (written is not null)
            return new DecisionOutcome(written, Refused: null);

        DecisionOutcome outcome;
        try
        {
            var decision = await WriteAsync(run, approvalId, ct);
            outcome = new DecisionOutcome(decision.Id, Refused: null);
            Log(AuditAction.DecisionExecuted, new { decision = decision.Decision.ToString() });
        }
        catch (DomainException refusal)
        {
            outcome = new DecisionOutcome(DecisionId: null, refusal.Message);
            Log(
                AuditAction.ToolDenied,
                new
                {
                    agent = identity.Agent,
                    tool = ToolNames.ExecuteDecision,
                    reason = refusal.Message,
                }
            );
        }

        // The decision, the status of the deal and the log line: all or nothing.
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return outcome;

        void Log(AuditAction action, object data) =>
            db.AuditEntries.Add(
                AuditEntry.Create(
                    identity.TenantId,
                    AuditActorType.System,
                    actorId: null,
                    action,
                    timeProvider.GetUtcNow(),
                    identity.DealId,
                    identity.RunId,
                    approvalId,
                    JsonSerializer.Serialize(data)
                )
            );
    }

    /// <summary>Checks everything first, so a refusal leaves nothing behind.</summary>
    private async Task<DealDecision> WriteAsync(
        AgentRun? run,
        Guid approvalId,
        CancellationToken ct
    )
    {
        var approval = await db
            .Approvals.AsNoTracking()
            .SingleOrDefaultAsync(a => a.Id == approvalId && a.RunId == identity.RunId, ct);
        if (run is null || approval is null)
            throw new DomainException($"Run {identity.RunId} has no approval {approvalId}.");

        var decision = DealDecision.Record(run, approval, timeProvider.GetUtcNow());

        // What Record cannot see in those two rows.
        if (decision.ApprovedBy != identity.UserId)
            throw new DomainException($"Approval {approvalId} was given by someone else.");
        if (
            await db.Approvals.AnyAsync(
                a => a.RunId == run.Id && a.Revision > approval.Revision,
                ct
            )
        )
            throw new DomainException($"Approval {approvalId} was replaced by a newer revision.");
        // Not the role in the token: it may have been taken away since.
        var role = await db
            .Users.Where(u => u.Id == decision.ApprovedBy)
            .Select(u => u.Role)
            .SingleAsync(ct);
        if (!role.MayDecide())
            throw new DomainException($"User {decision.ApprovedBy} may no longer decide.");

        var deal = await db.Deals.SingleAsync(d => d.Id == run.DealId, ct);
        deal.MarkDecided();
        db.DealDecisions.Add(decision);
        return decision;
    }
}

/// <summary>
/// One of the two is set. A refusal is an answer and not an error: trying again does not help. After
/// an error, such as a lost database connection, it does.
/// </summary>
public sealed record DecisionOutcome(Guid? DecisionId, string? Refused);
