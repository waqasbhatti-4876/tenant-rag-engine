using System.Text;
using TenantRag.Domain.Chunks;

namespace TenantRag.Application.Ingestion;

/// <summary>
/// Turns parsed elements into parent chunks (one section, read by the LLM) and
/// child chunks (small pieces of it, searched by vector). See 03-ingestion-pipeline.md §4.2.
/// </summary>
public sealed class DocumentChunker(ITokenCounter tokens)
{
    public const int ParentMaxTokens = 1500;
    public const int ChildMaxTokens = 300;
    public const int OverlapTokens = 50;

    private readonly PieceSplitter _splitter = new(tokens, ChildMaxTokens);

    public IReadOnlyList<Chunk> Split(Guid tenantId, Guid documentId, ParsedDocument document)
    {
        var chunks = new List<Chunk>();

        foreach (var section in GroupIntoSections(document.Elements))
        {
            var pieces = section.Body.SelectMany(_splitter.Split);

            foreach (var parentPieces in PackParents(pieces))
            {
                var content = Join(parentPieces);
                var parent = Chunk.CreateParent(
                    tenantId,
                    documentId,
                    chunks.Count,
                    section.Heading,
                    content,
                    tokens.Count(content),
                    parentPieces.Min(p => p.Box.Page),
                    parentPieces.Max(p => p.Box.Page),
                    Boxes(parentPieces)
                );

                chunks.Add(parent);

                foreach (var childPieces in PackChildren(parentPieces))
                {
                    content = Join(childPieces);
                    chunks.Add(
                        Chunk.CreateChild(
                            parent,
                            chunks.Count,
                            content,
                            tokens.Count(content),
                            childPieces.Min(p => p.Box.Page),
                            childPieces.Max(p => p.Box.Page),
                            Boxes(childPieces)
                        )
                    );
                }
            }
        }

        return chunks;
    }

    private sealed record Section(string? Heading, List<ParsedElement> Body);

    /// <summary>A heading starts a new section. Headings directly under each other become "A > B".</summary>
    private static List<Section> GroupIntoSections(IReadOnlyList<ParsedElement> elements)
    {
        var sections = new List<Section>();
        var headings = new List<ParsedElement>();
        Section? current = null;

        foreach (var element in elements)
        {
            if (element.Type == ParsedElementType.Heading)
            {
                headings.Add(element);
                continue;
            }

            if (current is null || headings.Count > 0)
            {
                current = new Section(HeadingPath(headings), []);
                sections.Add(current);
                headings.Clear();
            }

            current.Body.Add(element);
        }

        // Headings at the very end have no body: keep their text as content so it can still be found.
        if (headings.Count > 0)
            sections.Add(new Section(null, headings));
        return sections;
    }

    private static string? HeadingPath(List<ParsedElement> headings) =>
        headings.Count == 0 ? null : string.Join(" > ", headings.Select(h => h.Text.Trim()));

    private static IEnumerable<List<Piece>> PackParents(IEnumerable<Piece> pieces)
    {
        var current = new List<Piece>();
        foreach (var piece in pieces)
        {
            if (current.Count > 0 && TotalTokens(current) + piece.Tokens > ParentMaxTokens)
            {
                yield return current;
                current = [];
            }

            current.Add(piece);
        }

        if (current.Count > 0)
            yield return current;
    }

    private static IEnumerable<List<Piece>> PackChildren(List<Piece> pieces)
    {
        var current = new List<Piece>();
        foreach (var piece in pieces)
        {
            if (piece.IsTable)
            {
                // A table is always a child of its own.
                if (current.Count > 0)
                    yield return current;
                yield return [piece];
                current = [];
                continue;
            }

            if (current.Count > 0 && TotalTokens(current) + piece.Tokens > ChildMaxTokens)
            {
                yield return current;
                current = LastSentences(current);
                if (TotalTokens(current) + piece.Tokens > ChildMaxTokens)
                    current = [];
            }

            current.Add(piece);
        }

        if (current.Count > 0)
            yield return current;
    }

    /// <summary>The overlap: whole sentences from the end of the previous child, up to 50 tokens.</summary>
    private static List<Piece> LastSentences(List<Piece> pieces)
    {
        var overlap = new List<Piece>();
        for (var i = pieces.Count - 1; i >= 0; i--)
        {
            if (TotalTokens(overlap) + pieces[i].Tokens > OverlapTokens)
                break;
            overlap.Insert(0, pieces[i]);
        }

        return overlap;
    }

    private static string Join(List<Piece> pieces)
    {
        var text = new StringBuilder(pieces[0].Text);
        foreach (var (previous, piece) in pieces.Zip(pieces.Skip(1)))
        {
            var sameElement = previous.ElementIndex == piece.ElementIndex;
            var seperator = (sameElement, previous.IsTable || piece.IsTable) switch
            {
                (true, false) => " ", // next sentence of the same paragraphs
                (true, true) => "\n", // next rows of the same table
                (false, false) => "\n", // next paragraph or list item
                (false, true) => "\n\n",
            };
            text.Append(seperator).Append(sameElement ? piece.FollowUpText : piece.Text);
        }

        return text.ToString();
    }

    private static int TotalTokens(List<Piece> pieces) => pieces.Sum(p => p.Tokens);

    private static List<BoundingBox> Boxes(List<Piece> pieces) =>
        pieces.Select(p => p.Box).Distinct().ToList();
}
