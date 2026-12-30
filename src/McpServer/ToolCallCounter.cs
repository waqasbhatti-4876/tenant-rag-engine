using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using TenantRag.Application.Agents;
using TenantRag.Domain.Agents;
using TenantRag.Infrastructure.Persistence;

namespace TenantRag.McpServer;

/// <summary>
/// Counts the tool calls of a step and its run. Here and not in the Worker, so a bug in the workflow
/// cannot skip it.
/// </summary>
public sealed class ToolCallCounter(
    AppDbContext db,
    RunIdentity identity,
    IOptions<ToolLimits> limits
)
{
    /// <returns>Null when the call may go on, otherwise a message for the model.</returns>
    public async Task<string?> TryCountAsync(CancellationToken ct)
    {
        // Both or neither: without a commit, the first update is undone.
        await using var transaction = await db.Database.BeginTransactionAsync(ct);

        // Check and count in one statement: of two calls at the same moment, the second waits for the
        // first and then sees its count.
        var step = db.AgentSteps.Where(s =>
            s.RunId == identity.RunId && s.StepKey == identity.Agent
        );
        var steps = await step.Where(s =>
                s.Status == AgentStepStatus.Running && s.ToolCalls < limits.Value.CallsPerStep
            )
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.ToolCalls, x => x.ToolCalls + 1), ct);

        var run = db.AgentRuns.Where(r => r.Id == identity.RunId && r.DealId == identity.DealId);
        var runs = await run.Where(r =>
                r.Status == AgentRunStatus.Running && r.ToolCalls < limits.Value.CallsPerRun
            )
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.ToolCalls, x => x.ToolCalls + 1), ct);

        if (steps == 1 && runs == 1)
        {
            await transaction.CommitAsync(ct);
            return null;
        }

        // A token outlives a cancelled run by a few minutes.
        var active =
            await step.AnyAsync(s => s.Status == AgentStepStatus.Running, ct)
            && await run.AnyAsync(r => r.Status == AgentRunStatus.Running, ct);
        return active
            ? "Tool call limit reached. Answer with what you have."
            : "This run is not active. Stop.";
    }
}
