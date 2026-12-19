// SPDX-License-Identifier: EUPL-1.2
using System.Text;
using System.Text.RegularExpressions;
using LyraEuropa.Documents.Pdf.Layout;
using LyraEuropa.Documents.Pdf.Text;

namespace LyraEuropa.Documents.Pdf.Editing;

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

    public static List<PdfRedaction> Find(PdfDocument document, Func<string, IEnumerable<(int Start, int Length)>> matches)
    {
        var areas = new List<PdfRedaction>();
        foreach (var page in document.Pages)
        {
            foreach (var line in PdfLayoutAnalyzer.Lines(page))
            {
                var (text, letters) = Flatten(line);
                foreach (var (start, length) in matches(text))
                {
                    if (Area(letters, start, length) is { } area)
                    {
                        areas.Add(new PdfRedaction(page.Number, area));
                    }
                }
            }
        }

        return areas;
    }

    public static IEnumerable<(int Start, int Length)> Ordinal(string text, string value, StringComparison comparison)
    {
        for (var index = text.IndexOf(value, comparison); index >= 0; index = text.IndexOf(value, index + value.Length, comparison))
        {
            yield return (index, value.Length);
        }
    }

    public static IEnumerable<(int Start, int Length)> Pattern(string text, Regex pattern) =>
        pattern.Matches(text).Where(m => m.Length > 0).Select(m => (m.Index, m.Length));

    // The line as text, and for each of its characters the letter that drew it (null for the spaces between words).
    private static (string Text, List<PdfLetter?> Letters) Flatten(PdfTextLine line)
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

        return (text.ToString(), letters);
    }

    private static PdfRectangle? Area(List<PdfLetter?> letters, int start, int length)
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
