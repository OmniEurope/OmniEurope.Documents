// SPDX-License-Identifier: EUPL-1.2
using System.Text;
using System.Text.RegularExpressions;

namespace LyraEuropa.Documents.Pdf.Text;

/// <summary>
/// What may follow the list of glyphs of a Type 1 font program without giving another glyph: PostScript words that make no name, no text and
/// read no other data, and names written in full (<c>/Courier findfont</c>), which the caller compares. A string, encrypted data or a word
/// unknown here may give a glyph that nothing shows: the program is then not read to its end.
/// </summary>
internal static class Type1Ending
{
    private const string Close = "closefile";

    // Fonts end with a few lines: past this length, the text is no ending.
    private const int LongestEnding = 10_000;

    // "ND" and "|-" are the usual words of a font for storing a glyph.
    private static readonly HashSet<string> Words = new(StringComparer.Ordinal)
    {
        "and", "begin", "cleartomark", Close, "currentdict", "currentfile", "def", "definefont", "dict", "dup", "end", "eq", "exch", "executeonly", "false", "findfont", "get", "if", "ifelse", "index", "known", "mark", "ne", "noaccess",
        "not", "or", "pop", "put", "readonly", "restore", "save", "true", "ND", "|-",
    };

    // The longest first: "cleartomark" ends with another word.
    private static readonly byte[][] ClosingWords = [.. Words.Where(w => w.All(char.IsAsciiLetterLower)).OrderByDescending(w => w.Length).Select(Encoding.ASCII.GetBytes)];

    // The entries of a font that every program names.
    private static readonly HashSet<string> Keys = new(StringComparer.Ordinal) { "CharStrings", "Encoding", "FontInfo", "FontName", "FontType", "Private", "UniqueID" };

    // A font program is untrusted input: the pattern matches in linear time and gives up after a fixed delay.
    private static readonly Regex Token = new(@"%[^\r\n]*|/?[^\s/\[\]{}()<>%]+|[()<>]", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking, Internal.RegexLimits.MatchTimeout);

    /// <summary>Where what only closes a program starts: zeros, white space, and PostScript words that name nothing, most often
    /// <c>cleartomark</c> or <c>cleartomark {restore}if</c>.</summary>
    public static int ClosingStart(ReadOnlySpan<byte> bytes)
    {
        for (var length = -1; length != bytes.Length;)
        {
            bytes = bytes.TrimEnd("0{} \t\r\n\f\0"u8);
            length = bytes.Length;
            foreach (var word in ClosingWords)
            {
                if (bytes.EndsWith(word))
                {
                    bytes = bytes[..^word.Length];
                    break;
                }
            }
        }

        return bytes.Length;
    }

    /// <summary>Whether nothing after the last glyph can give another one.</summary>
    /// <param name="program">The program.</param>
    /// <param name="text">Its private part.</param>
    /// <param name="start">Where the last glyph stops.</param>
    /// <param name="names">Receives the names met on the way.</param>
    /// <param name="end">Where the text after the last glyph stops.</param>
    public static bool Read(Type1Program program, string text, int start, ICollection<string> names, out int end)
    {
        var stop = program.EndOfText(start);
        var close = text.IndexOf(Close, start, stop - start, StringComparison.Ordinal);

        // Bytes of the encrypted text may look like zeros: the word that closes the file is whole all the same.
        end = Math.Clamp(program.Closing, close < 0 ? start : close + Close.Length, stop);
        if (end - start > LongestEnding)
        {
            return false;
        }

        var (isHarmless, isFirst) = (true, true);
        foreach (var token in Token.Matches(text[start..end]).Select(m => m.Value).Where(t => t[0] != '%'))
        {
            // The first word stores the last glyph: a font may give it any name.
            var isName = token[0] == '/' || token.All(char.IsAsciiDigit) || (isFirst && !"()<>".Contains(token[0], StringComparison.Ordinal));
            var word = token.TrimStart('/');
            isFirst = false;
            if (isName && !Words.Contains(word) && !Keys.Contains(word))
            {
                names.Add(word);
            }

            isHarmless &= isName || Words.Contains(token);
        }

        return isHarmless && program.IsAllRead && stop >= program.Closing;
    }
}
