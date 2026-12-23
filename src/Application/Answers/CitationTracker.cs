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
    private const int MaxMarkerLength = 16;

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
            open >= 0 && text.IndexOf(']', open) < 0 && text.Length - open <= MaxMarkerLength
                ? text[open..]
                : "";

        return found;
    }

    /// <summary>
    /// The answer as it is saved: markers that point to no source are removed ("[9]" of 6 sources),
    /// and "[1, 9]" keeps only "[1]". Run once, on the whole answer, after the stream ended (04 §6).
    /// </summary>
    /// <returns>The cleaned answer, and how many source numbers were removed (for the log).</returns>
    public static (string Text, int Removed) RemoveInvalidMarkers(string answer, int sourceCount)
    {
        var removed = 0;
        var text = MarkerWithSpace()
            .Replace(answer, marker =>
            {
                var numbers = marker
                    .Groups[2]
                    .Value.Split(',')
                    .Select(n => int.Parse(n.Trim(), CultureInfo.InvariantCulture))
                    .ToList();
                var valid = numbers.Where(n => n >= 1 && n <= sourceCount).ToList();
                removed += numbers.Count - valid.Count;

                if (valid.Count == numbers.Count)
                    return marker.Value;

                // Nothing left: drop the marker and the space before it ("rose [9]." → "rose.").
                return valid.Count == 0
                    ? ""
                    : marker.Groups[1].Value + "[" + string.Join(", ", valid) + "]";
            })
            .Trim();
        return (text, removed);
    }

    [GeneratedRegex(@"\[(\d{1,3}(?:\s*,\s*\d{1,3})*)\]")]
    private static partial Regex Marker();

    [GeneratedRegex(@"(\s?)\[(\d{1,3}(?:\s*,\s*\d{1,3})*)\]")]
    private static partial Regex MarkerWithSpace();
}
