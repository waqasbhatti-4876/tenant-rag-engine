using Hangfire;
using TenantRag.Application.Evals;
using TenantRag.Application.Tenancy;

namespace TenantRag.Infrastructure.Evals;

/// <summary>
/// Runs one eval run in the background, in the Api: it has the question pipeline and its keys (07 §5).
/// One run at a time, on the Api's own Hangfire queue; the Worker's server does not take this queue.
/// </summary>
public sealed class EvalRunJob(TenantContext tenantContext, EvalRunner runner)
{
    public const string Queue = "evals";

    // Never again by itself: every run is paid. A run that stopped is started again by hand.
    [AutomaticRetry(Attempts = 0)]
    public async Task RunAsync(Guid tenantId, Guid runId, CancellationToken cancellationToken)
    {
        // First, always: without a tenant, the query filters and RLS return nothing (ADR-001).
        tenantContext.SetTenant(tenantId);
        await runner.RunAsync(runId, cancellationToken);
    }
}

/// <summary>Stores the job in Postgres (hangfire schema), on the evals queue.</summary>
public sealed class HangfireEvalQueue(IBackgroundJobClient jobs) : IEvalQueue
{
    // Hangfire swaps CancellationToken.None for the server's shutdown token when the job runs.
    public void Enqueue(Guid tenantId, Guid runId) =>
        jobs.Enqueue<EvalRunJob>(EvalRunJob.Queue, job =>
            job.RunAsync(tenantId, runId, CancellationToken.None)
        );
}
