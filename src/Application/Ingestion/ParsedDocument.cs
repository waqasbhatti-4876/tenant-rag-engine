using TenantRag.Domain.Chunks;

namespace TenantRag.Application.Ingestion;

/// <summary>What the parser service found in a PDF, in reading order.</summary>
public sealed record ParsedDocument(int PageCount, IReadOnlyList<ParsedElement> Elements);

/// <param name="Text">For tables: the table as markdown.</param>
/// <param name="Box">Where it is on the page (includes the page number).</param>
public sealed record ParsedElement(ParsedElementType Type, string Text, BoundingBox Box);

public enum ParsedElementType
{
    Heading,
    Paragraph,
    ListItem,
    Table,
}
