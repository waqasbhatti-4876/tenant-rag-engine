using TenantRag.Domain.Documents;

namespace TenantRag.Api.Realtime;

/// <summary>What the browser receives (05 §6.3). No tenant id: the group already is the tenant.</summary>
public sealed record DocumentStatusMessage(
    Guid DocumentId,
    DocumentStatus Status,
    double? Progress,
    string? Error
);
