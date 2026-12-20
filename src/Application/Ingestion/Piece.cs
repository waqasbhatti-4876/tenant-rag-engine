using TenantRag.Domain.Chunks;

namespace TenantRag.Application.Ingestion;

/// <summary>The smallest unit we never cut: one sentence, or a group of table rows.</summary>
/// <param name="ElementIndex">Which parsed element it came from.</param>
/// <param name="Text">The text on its own (table pieces start with the header row).</param>
/// <param name="FollowUpText">The text when it directly follows another piece of the same element (no repeated header).</param>
internal sealed record Piece(
    int ElementIndex,
    bool IsTable,
    string Text,
    string FollowUpText,
    int Tokens,
    BoundingBox Box
);
