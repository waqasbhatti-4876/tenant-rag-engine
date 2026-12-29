using TenantRag.Domain.Chunks;
using TenantRag.Domain.Common;

namespace TenantRag.Domain.Agents;

/// <summary>The passage that proves a finding, already checked: these words are on that page.</summary>
public sealed record FindingSource(
    Guid DocumentId,
    Guid ChunkId,
    string Quote,
    int Page,
    IReadOnlyList<BoundingBox> BoundingBoxes
);

/// <summary>The result of one check in one revision of a run. Never changed after it was written.</summary>
public sealed class Finding : Entity, ITenantOwned
{
    public Guid TenantId { get; private set; }
    public Guid RunId { get; private set; }

    /// <summary>1, then one more after every edit by a reviewer.</summary>
    public int Revision { get; private set; }

    /// <summary>E.g. LTV_LIMIT.</summary>
    public string CheckCode { get; private set; } = null!;

    public CheckOutcome Result { get; private set; }
    public Severity Severity { get; private set; }
    public string Title { get; private set; } = null!;
    public string Detail { get; private set; } = null!;

    /// <summary>The exact words from the document; null when the proof is a calculation.</summary>
    public string? Quote { get; private set; }

    /// <summary>Document and chunk become null when the document is deleted: the quote stays.</summary>
    public Guid? DocumentId { get; private set; }
    public Guid? ChunkId { get; private set; }

    public int? Page { get; private set; }
    public IReadOnlyList<BoundingBox> BoundingBoxes { get; private set; } = [];

    private Finding() { } // used by EF Core

    /// <param name="source">Null for a calculated check, or when nothing was proven.</param>
    public static Finding Create(
        Guid tenantId,
        Guid runId,
        int revision,
        string checkCode,
        CheckOutcome result,
        Severity severity,
        string title,
        string detail,
        FindingSource? source
    )
    {
        if (tenantId == Guid.Empty)
            throw new ArgumentException("Tenant is required.", nameof(tenantId));
        if (runId == Guid.Empty)
            throw new ArgumentException("Run is required.", nameof(runId));
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(revision);
        ArgumentException.ThrowIfNullOrWhiteSpace(checkCode);
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        ArgumentException.ThrowIfNullOrWhiteSpace(detail);
        // Otherwise a failed check could look harmless, or a pass could raise the risk.
        if ((result == CheckOutcome.Pass) != (severity == Severity.Info))
            throw new ArgumentException(
                "Info is for a pass, and only for a pass.",
                nameof(severity)
            );
        if (source is not null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(source.Quote);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(source.Page);
        }

        return new Finding
        {
            TenantId = tenantId,
            RunId = runId,
            Revision = revision,
            CheckCode = checkCode,
            Result = result,
            Severity = severity,
            Title = title,
            Detail = detail,
            Quote = source?.Quote,
            DocumentId = source?.DocumentId,
            ChunkId = source?.ChunkId,
            Page = source?.Page,
            BoundingBoxes = source?.BoundingBoxes ?? [],
        };
    }
}
