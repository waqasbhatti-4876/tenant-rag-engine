using TenantRag.Domain.Chunks;

namespace TenantRag.Application.Answers;

/// <summary>
/// One numbered source [n] in the answer prompt: a parent chunk (a whole section), plus the child
/// chunks inside it that the search found. A citation highlights the children, not the whole section (04 §4).
/// </summary>
public sealed record Source(
    int Number,
    Guid DocumentId,
    string DocumentName,
    int PageStart,
    int PageEnd,
    string Text,
    IReadOnlyList<SourceMatch> Matches
);

/// <summary>A child chunk the search found, with its boxes to highlight in the PDF.</summary>
public sealed record SourceMatch(Guid ChunkId, IReadOnlyList<BoundingBox> BoundingBoxes);
