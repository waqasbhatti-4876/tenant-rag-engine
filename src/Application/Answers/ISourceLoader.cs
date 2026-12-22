namespace TenantRag.Application.Answers;

public interface ISourceLoader
{
    /// <summary>
    /// Loads the given child chunks of the current tenant with their parents and builds the sources.
    /// Ids of other tenants, or of deleted chunks, are skipped.
    /// </summary>
    Task<IReadOnlyList<Source>> LoadAsync(
        IReadOnlyList<Guid> childIdsBestFirst,
        CancellationToken cancellationToken
    );
}
