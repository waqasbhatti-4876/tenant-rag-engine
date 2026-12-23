using System.Globalization;
using System.Text.RegularExpressions;

namespace TenantRag.Application.Answers;

/// <summary>
/// Finds the markers [1], [2][3] or [1, 2] in an answer while it streams in, so each source is sent
/// to the browser the first time it is cited (04 §6). A marker can arrive in pieces ("[" then "2]").
/// </summary>
public sealed partial class CitationTracker(int sourceCount)
{
    /// <summary>Longer than any real marker: "[1, 2, 3]" is 9 characters.</summary>
    private const int MaxMArkerLength = 16;

    private readonly HashSet<int> _cited = [];
    private string _unfinished = "";

    /// <returns>The source numbers cited for the first time in this piece, in order.</returns>
    public IReadOnlyList<int> Add(string piece)
    {
        var text = _unfinished + piece;
        var found = new List<int>();

        foreach (Match marker in Marker().Matches(text))
        {
            foreach (var number in marker.Groups[1].Value.Split(','))
            {
                var n = int.Parse(
                    number,
                    NumberStyles.AllowLeadingWhite | NumberStyles.AllowTrailingWhite,
                    CultureInfo.InvariantCulture
                );

                // [9] with 6 sources points nowhere: no citation (the saved answer drops it, Step 16).
                if (n >= 1 && n <= sourceCount && _cited.Add(n))
                    found.Add(n);
            }
        }

        // Keep a marker that is not closed yet ("[1" or "[") for the next piece.
        var open = text.LastIndexOf('[');
        _unfinished =
            open >= 0 && text.IndexOf(']', open) < 0 && text.Length - open <= MaxMArkerLength
                ? text[open..]
                : "";

        return found;
    }

    [GeneratedRegex(@"\[(\d{1,3}(?:\s*,\s*\d{1,3})*)\]")]
    private static partial Regex Marker();
}
