using Microsoft.Extensions.Diagnostics.HealthChecks;
using TenantRag.Application.Documents;

namespace TenantRag.Api.Health;

public sealed class StorageHealthCheck(IDocumentStorage storage) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken = default
    ) =>
        await storage.IsAvailableAsync(cancellationToken)
            ? HealthCheckResult.Healthy()
            : HealthCheckResult.Unhealthy("Document storage bucket is not reachable.");
}
