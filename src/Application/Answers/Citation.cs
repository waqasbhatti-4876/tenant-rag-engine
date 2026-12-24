using TenantRag.Domain.Chunks;

namespace TenantRag.Application.Answers;

/// <summary>What the browser needs to show a source [n] and highlight it in the PDF (05 §6.2).</summary>
/// <param name="Page">The page to open: where the first matching passage starts.</param>
/// <param name="BoundingBoxes">The boxes of the matching passages, not of the whole section.</param>
/// <param name="Snippet">The start of the section, shown on hover.</param>
public sealed record Citation(
    int N,
    Guid DocumentId,
    string FileName,
    int Page,
    IReadOnlyList<BoundingBox> BoundingBoxes,
    string Snippet
)
{
    public const int SnippetLength = 200;

    public static Citation From(Source source)
    {
        var boxes = source.Matches.SelectMany(m => m.BoundingBoxes).ToList();

        return new Citation(
            source.Number,
            source.DocumentId,
            source.DocumentName,
            boxes.Count > 0 ? boxes[0].Page : source.PageStart,
            boxes,
            SnippetOf(source.Text)
        );
    }

    /// <summary>The start of a section, as shown on hover. Also used when a saved chat is loaded again.</summary>
    public static string SnippetOf(string sectionText) =>
        sectionText.Length <= SnippetLength
            ? sectionText
            : sectionText[..SnippetLength].TrimEnd() + "…";
}
