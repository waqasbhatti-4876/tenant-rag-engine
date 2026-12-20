namespace TenantRag.Domain.Common;

/// <summary>Thrown when an operation would break a business rule (e.g. an invalid status change).</summary>
public sealed class DomainException(string message) : Exception(message);
