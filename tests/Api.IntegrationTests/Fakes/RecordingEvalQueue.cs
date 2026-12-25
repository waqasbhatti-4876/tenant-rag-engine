using System.Collections.Concurrent;
using TenantRag.Application.Evals;

namespace TenantRag.Api.IntegrationTests.Fakes;

/// <summary>Stands in for Hangfire in Api tests: remembers which runs were queued, runs nothing (nothing is paid).</summary>
public sealed class RecordingEvalQueue : IEvalQueue
{
    public ConcurrentQueue<(Guid TenantId, Guid RunId)> Runs { get; } = new();

    public void Enqueue(Guid tenantId, Guid runId) => Runs.Enqueue((tenantId, runId));
}
