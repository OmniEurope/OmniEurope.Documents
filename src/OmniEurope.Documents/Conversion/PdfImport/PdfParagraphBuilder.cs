// SPDX-License-Identifier: EUPL-1.2
using System.Text;
using OmniEurope.Documents.Pdf.Layout;
using OmniEurope.Documents.Pdf.Text;
using OmniEurope.Documents.Word;

namespace OmniEurope.Documents.Conversion.PdfImport;

/// <summary>
/// Turns a block of text into a paragraph: its lines joined by spaces (a word hyphenated at a line end joined
/// again), runs of the same bold, italic and size kept together, a heading written with its heading style alone.
/// </summary>
internal static class PdfParagraphBuilder
{
    public static WordParagraph Build(PdfTextBlock block, PdfTextStyles styles, bool allowHeading)
    {
        var level = allowHeading ? styles.HeadingLevel(block) : 0;
        if (level > 0)
        {
            return new WordParagraph(string.Concat(Pieces(block).Select(p => p.Separator + p.Text)), "Heading" + level.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }

        var paragraph = new WordParagraph();
        foreach (var (text, style) in Runs(Pieces(block)))
        {
            paragraph.AddText(text, Properties(style, styles));
        }

        return paragraph;
    }

    /// <summary>Joins two lines of one paragraph: a space, or nothing after a hyphen ending the first line (the hyphen
    /// itself dropped when it cuts a word the second line goes on with in lower case).</summary>
    public static string Join(string first, string second) => LineEnd(first, second) switch
    {
        HyphenEnd.Cut => first[..^1] + second,
        HyphenEnd.Kept => first + second,
        _ => first + " " + second,
    };

    /// <summary>How the last word of a line ends before the first word of the next line: a hyphen after a letter is
    /// kept before a capital or a digit (a compound such as a double first name) and cuts the word before a lower case
    /// letter; a soft hyphen always cuts the word.</summary>
    public static HyphenEnd LineEnd(string end, string next)
    {
        if (end.Length < 2 || next.Length == 0 || !char.IsLetter(end[^2]))
        {
            return HyphenEnd.None;
        }

        return end[^1] switch
        {
            '\u00AD' => HyphenEnd.Cut,
            '-' or '\u2010' => char.IsLower(next[0]) ? HyphenEnd.Cut : HyphenEnd.Kept,
            _ => HyphenEnd.None,
        };
    }

    // Each run of letters of one style with the separator before it: a space between words, nothing inside a word;
    // a word cut by a hyphen at a line end loses the hyphen and the next word follows it with no space.
    private static List<(string Separator, string Text, RunStyle Style)> Pieces(PdfTextBlock block)
    {
        var words = block.Lines.SelectMany((line, l) => line.Words.Select((word, w) => (Word: word, StartsLine: l > 0 && w == 0))).ToList();
        var pieces = new List<(string, string, RunStyle)>(words.Count);
        var separator = string.Empty;
        for (var i = 0; i < words.Count; i++)
        {
            var letters = words[i].Word.Letters;
            var end = i + 1 < words.Count && words[i + 1].StartsLine ? LineEnd(words[i].Word.Text, words[i + 1].Word.Text) : HyphenEnd.None;
            var cut = end == HyphenEnd.Cut && letters.Count > 1;
            foreach (var run in StyleRuns(cut ? letters.Take(letters.Count - 1) : letters))
            {
                pieces.Add((separator, run.Text, run.Style));
                separator = string.Empty;
            }

            separator = end == HyphenEnd.None ? " " : string.Empty;
        }

        return pieces;
    }

    // The letters of a word grouped by style, in order.
    private static IEnumerable<(string Text, RunStyle Style)> StyleRuns(IEnumerable<PdfLetter> letters)
    {
        var text = new StringBuilder();
        RunStyle? current = null;
        foreach (var letter in letters)
        {
            var style = RunStyle.Of(letter);
            if (current is { } previous && previous != style)
            {
                yield return (text.ToString(), previous);
                text.Clear();
            }

            text.Append(letter.Value);
            current = style;
        }

        if (current is { } last)
        {
            yield return (text.ToString(), last);
        }
    }

    // Pieces of one style merged into a run; the space at a change of style goes to the run without bold or italic,
    // the one before it when both are plain.
    private static List<(string Text, RunStyle Style)> Runs(List<(string Separator, string Text, RunStyle Style)> pieces)
    {
        var runs = new List<(StringBuilder Text, RunStyle Style)>();
        foreach (var (space, text, style) in pieces)
        {
            var separator = space;
            if (runs.Count > 0 && runs[^1].Style == style)
            {
                runs[^1].Text.Append(separator).Append(text);
                continue;
            }

            if (runs.Count > 0 && runs[^1].Style.IsPlain)
            {
                runs[^1].Text.Append(separator);
                separator = string.Empty;
            }

            runs.Add((new StringBuilder(separator).Append(text), style));
        }

        return runs.Select(r => (r.Text.ToString(), r.Style)).ToList();
    }

    private static WordRunProperties? Properties(RunStyle style, PdfTextStyles styles)
    {
        var size = styles.RunSize(style.Size);
        return style.Bold || style.Italic || size is not null
            ? new WordRunProperties { Bold = style.Bold ? true : null, Italic = style.Italic ? true : null, FontSize = size }
            : null;
    }

    private readonly record struct RunStyle(bool Bold, bool Italic, double Size)
    {
        public bool IsPlain => !Bold && !Italic;

        public static RunStyle Of(PdfLetter letter) => new(FontStyle.IsBold(letter.FontName), FontStyle.IsItalic(letter.FontName), Math.Round(letter.FontSize, 1));
    }
}

/// <summary>How a line ends before the next line of its paragraph.</summary>
internal enum HyphenEnd
{
    /// <summary>No hyphen: the lines are joined by a space.</summary>
    None,

    /// <summary>A hyphen cutting a word: dropped, the lines joined with no space.</summary>
    Cut,

    /// <summary>A hyphen of a compound word: kept, the lines joined with no space.</summary>
    Kept,
}
