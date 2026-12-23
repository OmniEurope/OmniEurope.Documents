// SPDX-License-Identifier: EUPL-1.2
using System.Text;

namespace LyraEuropa.Documents.Pdf.Editing;

/// <summary>
/// The letters removed from a page, put back in the order they are read in, whatever the order they were drawn in and
/// the room between them: a form writes one letter in each box, some programs draw a line from its end, a title may run
/// from top to bottom.
/// </summary>
internal sealed class RemovedGlyphs
{
    private readonly List<Glyph> _glyphs = [];

    /// <summary>A letter in the axes of its line: along it, and across it upwards.</summary>
    private readonly record struct Glyph(string Text, int Turn, double Along, double End, double Across, double Size);

    public void Add(string text, (double X, double Y) start, (double X, double Y) end, double size)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return;
        }

        // Lines are compared with those that run the same way, to the nearest quarter of a turn.
        var turn = ((int)Math.Round(Math.Atan2(end.Y - start.Y, end.X - start.X) / (Math.PI / 2)) + 4) % 4;
        (double Along, double Across) Turned((double X, double Y) p) => turn switch { 0 => (p.X, p.Y), 1 => (p.Y, -p.X), 2 => (-p.X, -p.Y), _ => (-p.Y, p.X) };
        var (from, to) = (Turned(start), Turned(end));
        _glyphs.Add(new Glyph(text, turn, from.Along, to.Along, from.Across, Math.Max(size, 1)));
    }

    /// <summary>The lines the letters make, then the words whose letters stand apart, along a line or in a column; the
    /// letters are forgotten.</summary>
    public IReadOnlyList<string> TakeLines()
    {
        var lines = new List<string>();
        foreach (var turned in _glyphs.GroupBy(g => g.Turn))
        {
            var rows = Grouped(turned.OrderByDescending(g => g.Across), g => g.Across).Select(Row).ToList();
            foreach (var row in rows)
            {
                var words = Words(row);
                lines.Add(string.Join(' ', words));
                AddApart(lines, words);
            }

            // A column is made of the letters alone on their line, or in their box.
            var alone = rows.SelectMany(row => row.Where((g, i) => g.Text.Length == 1 && (i == 0 || IsApart(row[i - 1], g)) && (i == row.Count - 1 || IsApart(g, row[i + 1]))));
            foreach (var column in Grouped(alone.OrderBy(g => g.Along), g => g.Along).Where(c => c.Count > 1))
            {
                AddApart(lines, column.OrderByDescending(g => g.Across).Select(g => g.Text).ToList());
            }
        }

        _glyphs.Clear();
        return lines;
    }

    // Letters whose place differs by less than half their size from the one before are together.
    private static IEnumerable<List<Glyph>> Grouped(IEnumerable<Glyph> sorted, Func<Glyph, double> place)
    {
        var group = new List<Glyph>();
        foreach (var glyph in sorted)
        {
            if (group.Count > 0 && Math.Abs(place(glyph) - place(group[^1])) > 0.5 * Math.Min(glyph.Size, group[^1].Size))
            {
                yield return group;
                group = [];
            }

            group.Add(glyph);
        }

        if (group.Count > 0)
        {
            yield return group;
        }
    }

    // The letters of a line in order; one drawn twice at nearly the same place to look bold counts once.
    private static List<Glyph> Row(List<Glyph> glyphs)
    {
        var row = new List<Glyph>();
        foreach (var glyph in glyphs.OrderBy(g => g.Along))
        {
            if (row.Count == 0 || row[^1].Text != glyph.Text || glyph.Along - row[^1].Along > 0.15 * glyph.Size)
            {
                row.Add(glyph);
            }
        }

        return row;
    }

    private static bool IsApart(Glyph left, Glyph right) => right.Along - left.End > 0.2 * right.Size;

    private static List<string> Words(List<Glyph> row)
    {
        var (words, word) = (new List<string>(), new StringBuilder());
        for (var i = 0; i < row.Count; i++)
        {
            if (i > 0 && IsApart(row[i - 1], row[i]))
            {
                words.Add(word.ToString());
                word.Clear();
            }

            word.Append(row[i].Text);
        }

        words.Add(word.ToString());
        return words;
    }

    private static void AddApart(List<string> lines, List<string> words) => lines.AddRange(RedactionTextForms.LettersApart(words));
}
