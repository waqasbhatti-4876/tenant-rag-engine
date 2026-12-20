using System.Text.RegularExpressions;

namespace TenantRag.Application.Ingestion;

/// <summary>Cuts one parsed element into pieces of at most <paramref name="maxTokens"/> tokens.</summary>
internal sealed partial class PieceSplitter(ITokenCounter tokens, int maxTokens)
{
    public IEnumerable<Piece> Split(ParsedElement element, int elementIndex)
    {
        var text = Clean(element.Text);
        if (text.Length == 0)
            return [];

        return element.Type == ParsedElementType.Table
            ? SplitTable(text).Select(t => NewPiece(t.Text, t.FollowUp, isTable: true))
            : SentenceEnd()
                .Split(text)
                .SelectMany(s => SplitLongText(s, maxTokens))
                .Select(s => NewPiece(s, s, isTable: false));

        Piece NewPiece(string own, string followUp, bool isTable) =>
            new Piece(elementIndex, isTable, own, followUp, tokens.Count(own), element.Box);
    }

    /// <summary>Layout padding costs tokens but carries no meaning: "Total......... 12" becomes "Total... 12".</summary>
    private static string Clean(string text)
    {
        text = Spaces().Replace(text, " ");
        text = Dashes().Replace(text, "---");
        return DotLeaders().Replace(text, "...").Trim();
    }

    /// <summary>Splits between rows, never inside one, and repeats the header so every piece makes sense alone.</summary>
    private IEnumerable<(string Text, string FollowUp)> SplitTable(string table)
    {
        if (tokens.Count(table) <= maxTokens)
        {
            yield return (table, table);
            yield break;
        }

        // Markdown: line 1 = column names, line 2 = |---|---|, then the rows.
        var lines = table.Split('\n');
        var header = string.Join('\n', lines.Take(2)) + '\n';
        // A huge header would leave no room for rows: keep it once, as an ordinary row.
        var repeatHeader = lines.Length > 2 && tokens.Count(header) <= maxTokens / 2;
        if (!repeatHeader)
            header = "";

        var room = maxTokens - tokens.Count(header);
        var rows = new List<string>();
        var rowsTokens = 0;
        var isFirst = true;

        foreach (
            var row in lines.Skip(repeatHeader ? 2 : 0).SelectMany(row => SplitLongText(row, room))
        )
        {
            var rowTokens = tokens.Count(row + '\n');
            if (rows.Count > 0 && rowsTokens + rowTokens > room)
            {
                yield return TakeRows();
            }

            rows.Add(row);
            rowsTokens += rowTokens;
        }

        if (rows.Count > 0)
            yield return TakeRows();

        (string, string) TakeRows()
        {
            var body = string.Join('\n', rows);
            var result = (header + body, isFirst ? header + body : body);
            rows.Clear();
            rowsTokens = 0;
            isFirst = false;
            return result;
        }
    }

    /// <summary>Last resort for one huge sentence or table row: cut in half, at a space if there is one.</summary>
    private IEnumerable<string> SplitLongText(string text, int limit)
    {
        if (text.Length < 2 || tokens.Count(text) <= limit)
            return [text];

        var middle = text.Length / 2;
        var space = text.LastIndexOf(' ', middle);
        var cut = space > 0 ? space : middle;
        return SplitLongText(text[..cut].TrimEnd(), limit)
            .Concat(SplitLongText(text[cut..].TrimStart(), limit));
    }

    // A space after . ! or ? that is followed by a capital letter, digit, quote or bracket.
    [GeneratedRegex("""(?<=[.!?])\s+(?=[\p{Lu}\d"“(])""")]
    private static partial Regex SentenceEnd();

    [GeneratedRegex(@"[ \t]{2,}")]
    private static partial Regex Spaces();

    [GeneratedRegex("-{4,}")]
    private static partial Regex Dashes();

    [GeneratedRegex(@"\.{4,}")]
    private static partial Regex DotLeaders();
}
