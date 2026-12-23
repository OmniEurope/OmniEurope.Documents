// SPDX-License-Identifier: EUPL-1.2
using System.Text;
using LyraEuropa.Documents.Pdf.Layout;
using LyraEuropa.Documents.Pdf.Text;

namespace LyraEuropa.Documents.Pdf.Editing;

/// <summary>What a search found: the areas of the occurrences on one line, and the pages where another one runs over
/// two lines or more, or has its letters drawn far apart, for which there is no area, then those read in part only.</summary>
internal sealed record RedactionFindings(IReadOnlyList<PdfRedaction> Areas, IReadOnlyList<int> SplitPages, IReadOnlyList<int> PartPages);

/// <summary>
/// Finds text on the pages and turns each occurrence into redaction areas. Each line of the layout is searched as
/// its words joined by single spaces; an occurrence gives one area per line, the union of the boxes of its letters,
/// drawn in slightly so the boxes of the letters around it, which may touch or overlap it, are not met.
/// </summary>
internal static class RedactionTextSearch
{
    // Share of the end letters' box width and height left out of the area on each side.
    private const double HorizontalInset = 0.25;
    private const double VerticalInset = 0.15;

    public static RedactionFindings Find(PdfDocument document, RedactionTarget target)
    {
        var areas = new List<PdfRedaction>();
        var split = new List<int>();
        foreach (var page in document.Pages)
        {
            var (lines, blocks) = PdfLayoutAnalyzer.LinesAndBlocks(page.Letters);
            var texts = new Dictionary<PdfTextLine, LineText>(ReferenceEqualityComparer.Instance);
            LineText TextOf(PdfTextLine line) => texts.TryGetValue(line, out var text) ? text : texts[line] = LineText.Of(line);
            areas.AddRange(lines.SelectMany(l => TextOf(l).Areas(target)).Select(a => new PdfRedaction(page.Number, a)));
            if (lines.Exists(l => target.IsSpacedOut(TextOf(l).Folded)) || blocks.Exists(b => RunsOver(b.Lines.Select(l => TextOf(l).Folded).ToList(), target)))
            {
                split.Add(page.Number);
            }
        }

        return new RedactionFindings(areas, split, document.Pages.Where(p => !p.HasAllLetters).Select(p => p.Number).ToList());
    }

    // Whether an occurrence starts on one line and ends on another, the lines joined by a space or, after a hyphen, by nothing.
    private static bool RunsOver(List<string> lines, RedactionTarget target)
    {
        if (lines.Count < 2)
        {
            return false;
        }

        var (spaced, joined) = (new StringBuilder(), new StringBuilder());
        var (spacedEnds, joinedEnds) = (new List<int>(), new List<int>());
        foreach (var line in lines)
        {
            if (spaced.Length > 0)
            {
                spacedEnds.Add(spaced.Length);
                spaced.Append(' ');
                var cut = RedactionTextForms.EndsCut(lines[spacedEnds.Count - 1]);
                joined.Length -= cut ? 1 : 0;
                joinedEnds.Add(joined.Length);
                joined.Append(cut ? string.Empty : " ");
            }

            spaced.Append(line);
            joined.Append(line);
        }

        return Crosses(spaced.ToString(), spacedEnds, target) || (joined.Length != spaced.Length && Crosses(joined.ToString(), joinedEnds, target));
    }

    // An end is where a line stops: a match crosses it when it holds a character before it and one after the space.
    private static bool Crosses(string text, List<int> ends, RedactionTarget target)
    {
        foreach (var (start, length) in target.Matches(text, folded: true))
        {
            var next = ends.BinarySearch(start + 1);
            next = next < 0 ? ~next : next;
            if (next < ends.Count && text.AsSpan(ends[next], Math.Max(0, start + length - ends[next])).Trim().Length > 0)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>A line as text, and for each of its characters the letter that drew it (null for the spaces between words).</summary>
    private sealed class LineText(string text, List<PdfLetter?> letters)
    {
        // Folded lazily: the text of most lines is already in the form everything is compared in.
        private readonly Lazy<(string Text, List<(int First, int Last)>? Sources)> _folded = new(() => Fold(text));

        public string Folded => _folded.Value.Text;

        public static LineText Of(PdfTextLine line)
        {
            var text = new StringBuilder();
            var letters = new List<PdfLetter?>();
            foreach (var word in line.Words)
            {
                if (text.Length > 0)
                {
                    text.Append(' ');
                    letters.Add(null);
                }

                foreach (var letter in word.Letters)
                {
                    text.Append(letter.Value);
                    letters.AddRange(Enumerable.Repeat<PdfLetter?>(letter, letter.Value.Length));
                }
            }

            return new LineText(text.ToString(), letters);
        }

        public IEnumerable<PdfRectangle> Areas(RedactionTarget target)
        {
            var found = target.Matches(text, folded: false).ToList();
            if (_folded.Value.Sources is { } sources)
            {
                found.AddRange(target.Matches(Folded, folded: true).Select(m => (sources[m.Start].First, sources[m.Start + m.Length - 1].Last - sources[m.Start].First + 1)));
            }
            else if (target.Folds)
            {
                found.AddRange(target.Matches(text, folded: true));
            }

            return found.Distinct().Select(m => Area(m.Start, m.Length)).OfType<PdfRectangle>();
        }

        // Each letter with the accents that follow it is folded on its own, so each character knows what drew it.
        private static (string Text, List<(int First, int Last)>? Sources) Fold(string text)
        {
            if (Ascii.IsValid(text))
            {
                return (text, null);
            }

            var folded = new StringBuilder(text.Length);
            var sources = new List<(int, int)>(text.Length);
            for (var i = 0; i < text.Length;)
            {
                var end = i + 1;
                while (end < text.Length && (RedactionTextForms.IsMark(text[end]) || char.IsLowSurrogate(text[end])))
                {
                    end++;
                }

                var cluster = RedactionTextForms.Fold(text[i..end]);
                folded.Append(cluster);
                sources.AddRange(Enumerable.Repeat((i, end - 1), cluster.Length));
                i = end;
            }

            return (folded.ToString(), sources);
        }

        private PdfRectangle? Area(int start, int length)
        {
            var hit = letters.Skip(start).Take(length).OfType<PdfLetter>().Distinct().Select(l => l.BoundingBox.Normalize()).ToList();
            if (hit.Count == 0)
            {
                return null;
            }

            var union = hit.Aggregate((a, b) => a.Union(b));
            var dx = Math.Min(hit[0].Width, hit[^1].Width) * HorizontalInset;
            var dy = Math.Min(hit[0].Height, hit[^1].Height) * VerticalInset;
            return new PdfRectangle(union.Left + dx, union.Bottom + dy, union.Right - dx, union.Top - dy);
        }
    }
}
