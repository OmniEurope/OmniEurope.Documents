// SPDX-License-Identifier: EUPL-1.2
using System.Globalization;
using System.Text;
using LyraEuropa.Documents.Html;
using LyraEuropa.Documents.Internal;
using LyraEuropa.Documents.Pdf.Objects;
using LyraEuropa.Documents.Text;

namespace LyraEuropa.Documents.Pdf.Editing;

/// <summary>
/// The forms one text can take in a file: written with ligatures, decomposed accents or full-width letters
/// (<see cref="Fold"/>), or encoded for a link (<c>%C3%A9</c>), a script (<c>\u00e9</c>) or rich text
/// (<c>&amp;eacute;</c>, a word cut by tags) (<see cref="Decoded"/>).
/// </summary>
internal static class RedactionTextForms
{
    // A value encoded several times over is decoded that far; no text is encoded in more ways than that.
    private const int MaxForms = 12;

    // Tags that end a word; the others (bold, a font change) can stand inside one.
    private static readonly HashSet<string> Breaks = new(StringComparer.OrdinalIgnoreCase)
    {
        "p", "br", "div", "li", "ul", "ol", "tr", "td", "th", "table", "h1", "h2", "h3", "h4", "h5", "h6", "body",
    };

    /// <summary>The text with ligatures and compatibility letters spelled out, accents composed, every space the
    /// same, and no invisible character (soft hyphen, zero-width space or joiner).</summary>
    public static string Fold(string text)
    {
        if (Ascii.IsValid(text))
        {
            return text;
        }

        var visible = new StringBuilder(text.Length);
        foreach (var c in Composed(text))
        {
            if (!IsInvisible(c))
            {
                visible.Append(char.IsWhiteSpace(c) && c is not ('\n' or '\r') ? ' ' : c);
            }
        }

        return visible.ToString();
    }

    /// <summary>The text with its Latin ligatures spelled out and its accents composed, nothing else changed: for a
    /// pattern, whose signs have a meaning.</summary>
    public static string FoldLetters(string text)
    {
        if (Ascii.IsValid(text))
        {
            return text;
        }

        var spelled = string.Concat(text.Select(c => c is >= '\uFB00' and <= '\uFB06' ? Composed(c.ToString()) : c.ToString()));
        try
        {
            return spelled.Normalize(NormalizationForm.FormC);
        }
        catch (ArgumentException)
        {
            // A lone surrogate: the text has no normal form.
            return spelled;
        }
    }

    /// <summary>The text without its white space.</summary>
    public static string WithoutSpaces(string text) => string.Concat(text.Where(c => !char.IsWhiteSpace(c)));

    /// <summary>The text with one space for each run of white space.</summary>
    public static string SingleSpaced(string text) => string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    /// <summary>The text with the words cut by a hyphen at the end of a line put together again.</summary>
    public static string Unhyphenated(string text)
    {
        var lines = text.Split('\n');
        var result = new StringBuilder(text.Length);
        for (var i = 0; i < lines.Length; i++)
        {
            var line = i > 0 ? lines[i].TrimStart() : lines[i];
            var cut = i < lines.Length - 1 ? line.TrimEnd() : line;
            result.Append(EndsCut(cut) && i < lines.Length - 1 ? cut[..^1] : i < lines.Length - 1 ? line + "\n" : line);
        }

        return result.ToString();
    }

    /// <summary>Whether a line ends with a hyphen that may cut a word.</summary>
    public static bool EndsCut(string line) => line.Length > 1 && line[^1] is '-' or '\u2010' && char.IsLetterOrDigit(line[^2]);

    /// <summary>The words made by letters or digits that stand alone one after the other: <c>B o b</c> makes <c>Bob</c>.</summary>
    public static IEnumerable<string> LettersApart(IEnumerable<string> words)
    {
        var run = new StringBuilder();
        foreach (var word in words.Append(string.Empty))
        {
            if (word.Length == 1)
            {
                run.Append(word);
                continue;
            }

            if (run.Length > 1)
            {
                yield return run.ToString();
            }

            run.Clear();
        }
    }

    // Letters that a copy typed on another keyboard writes otherwise, and that are no letter with an accent.
    private static readonly Dictionary<char, string> Respelled = new()
    {
        ['ß'] = "ss", ['ẞ'] = "SS", ['œ'] = "oe", ['Œ'] = "OE", ['æ'] = "ae", ['Æ'] = "AE", ['ø'] = "o", ['Ø'] = "O", ['ł'] = "l", ['Ł'] = "L", ['đ'] = "d", ['Đ'] = "D", ['ð'] = "d", ['Ð'] = "D", ['þ'] = "th", ['Þ'] = "Th", ['ı'] = "i",
    };

    /// <summary>The text without its accents, for a copy typed without them: <c>Straße</c> becomes <c>Strasse</c>.</summary>
    public static string WithoutAccents(string text)
    {
        if (Ascii.IsValid(text))
        {
            return text;
        }

        try
        {
            return string.Concat(text.Normalize(NormalizationForm.FormD).Where(c => !IsMark(c)).Select(c => Respelled.TryGetValue(c, out var letters) ? letters : c.ToString()));
        }
        catch (ArgumentException)
        {
            // A lone surrogate: the text has no normal form.
            return text;
        }
    }

    public static bool IsMark(char c) => CharUnicodeInfo.GetUnicodeCategory(c) is UnicodeCategory.NonSpacingMark or UnicodeCategory.EnclosingMark;

    /// <summary>The text from its last character to its first, when it has letters written from right to left: some
    /// programs draw them, and store them, in the order they are seen.</summary>
    public static string? Reversed(string text)
    {
        if (!text.Any(c => c is (>= '\u0590' and <= '\u08FF') or (>= '\uFB1D' and <= '\uFEFC')))
        {
            return null;
        }

        var letters = text.ToCharArray();
        Array.Reverse(letters);
        return new string(letters);
    }

    private static bool IsInvisible(char c) => c is '\u00AD' or '\u2060' or '\uFEFF' or (>= '\u200B' and <= '\u200F');

    private static string Composed(string text)
    {
        try
        {
            return UnicodeCompatibility.NormalizeKc(text);
        }
        catch (ArgumentException)
        {
            // A lone surrogate: the text has no normal form.
            return text;
        }
    }

    /// <summary>The texts a string may stand for: a text string, or UTF-8 or UTF-16 stored without saying so.</summary>
    public static IEnumerable<string> Of(PdfString value)
    {
        yield return value.ToText();
        if (Unmarked(value.Bytes) is { } text)
        {
            yield return text;
        }
    }

    /// <summary>The texts the bytes of a stream may stand for.</summary>
    public static IEnumerable<string> Of(byte[] data)
    {
        yield return PdfTextEncoding.Decode(data);
        if (Unmarked(data) is { } text)
        {
            yield return text;
        }
    }

    private static string? Unmarked(byte[] bytes)
    {
        if (bytes.AsSpan().StartsWith((ReadOnlySpan<byte>)[0xFF, 0xFE]))
        {
            return Encoding.Unicode.GetString(bytes);
        }

        return !Ascii.IsValid(bytes) && TextEncodingDetector.IsValidUtf8(bytes) ? Encoding.UTF8.GetString(bytes) : null;
    }

    /// <summary>The value, then what it reads as once decoded: percent escapes, script escapes, character
    /// references, tags, the plus signs of a query, the zeros of UTF-16 read as bytes.</summary>
    public static IReadOnlyList<string> Decoded(string value)
    {
        var forms = new List<string> { value };
        for (var i = 0; i < forms.Count; i++)
        {
            foreach (var form in new[] { Percent(forms[i]), Script(forms[i]), References(forms[i]), Untagged(forms[i]), Spaced(forms[i]), WithoutZeros(forms[i]), WithoutLanguages(forms[i]) })
            {
                if (form is not null && forms.Count < MaxForms && !forms.Contains(form))
                {
                    forms.Add(form);
                }
            }
        }

        return forms;
    }

    // UTF-16 text may name its language between two escape characters, inside a word too.
    private static string? WithoutLanguages(string text)
    {
        var start = text.IndexOf('\u001B');
        if (start < 0)
        {
            return null;
        }

        var result = new StringBuilder(text.Length);
        for (var at = 0; at < text.Length; at++)
        {
            var end = text[at] == '\u001B' && at + 1 < text.Length ? text.IndexOf('\u001B', at + 1, Math.Min(8, text.Length - at - 1)) : -1;
            if (end > 0)
            {
                at = end;
            }
            else
            {
                result.Append(text[at]);
            }
        }

        return result.ToString();
    }

    private static string? WithoutZeros(string text) => text.Contains('\0') ? text.Replace("\0", string.Empty, StringComparison.Ordinal) : null;

    private static string? Spaced(string text) => text.Contains('+') ? text.Replace('+', ' ') : null;

    private static string? References(string text) => text.Contains('&') ? HtmlCharacterReferences.Decode(text, attribute: false) : null;

    private static string? Percent(string text)
    {
        if (!text.Contains('%'))
        {
            return null;
        }

        var result = new StringBuilder(text.Length);
        var run = new List<byte>();
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] == '%' && Hex(text, i + 1, 2) is { } value)
            {
                run.Add((byte)value);
                i += 2;
                continue;
            }

            Flush(run, result);
            result.Append(text[i]);
        }

        Flush(run, result);
        return result.ToString();
    }

    // Escaped bytes are UTF-8 nearly everywhere, Latin-1 in old links.
    private static void Flush(List<byte> run, StringBuilder result)
    {
        if (run.Count > 0)
        {
            var bytes = run.ToArray();
            result.Append(TextEncodingDetector.IsValidUtf8(bytes) ? Encoding.UTF8.GetString(bytes) : Encoding.Latin1.GetString(bytes));
            run.Clear();
        }
    }

    private static int? Hex(string text, int start, int digits) =>
        start + digits <= text.Length && int.TryParse(text.AsSpan(start, digits), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var value) ? value : null;

    private static string? Script(string text)
    {
        if (!text.Contains('\\'))
        {
            return null;
        }

        var result = new StringBuilder(text.Length);
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] == '\\' && i + 1 < text.Length)
            {
                i += Escape(text, i + 1, result);
            }
            else
            {
                result.Append(text[i]);
            }
        }

        return result.ToString();
    }

    // Appends what the escape at "start" (after the backslash) stands for; returns its length.
    private static int Escape(string text, int start, StringBuilder result)
    {
        var c = text[start];
        if (c == 'u' && Hex(text, start + 1, 4) is { } unit)
        {
            result.Append((char)unit);
            return 5;
        }

        if (c == 'x' && Hex(text, start + 1, 2) is { } value)
        {
            result.Append((char)value);
            return 3;
        }

        // \u{1F600}: six digits at most.
        if (c == 'u' && start + 1 < text.Length && text[start + 1] == '{' && text.IndexOf('}', start, Math.Min(9, text.Length - start)) is var end and > 0
            && Hex(text, start + 2, end - start - 2) is { } point && Rune.IsValid(point))
        {
            result.Append(char.ConvertFromUtf32(point));
            return end - start + 1;
        }

        return Octal(text, start, result);
    }

    private static int Octal(string text, int start, StringBuilder result)
    {
        var (value, length) = (0, 0);
        while (length < 3 && start + length < text.Length && text[start + length] is >= '0' and <= '7')
        {
            value = (value * 8) + (text[start + length++] - '0');
        }

        result.Append(length == 0 ? text[start] is 'n' or 'r' or 't' ? ' ' : text[start] : (char)value);
        return Math.Max(length, 1);
    }

    /// <summary>The text a rich text shows: without its tags, its character references read.</summary>
    public static string Plain(string rich)
    {
        var text = Untagged(rich) ?? rich;
        return References(text) ?? text;
    }

    private static string? Untagged(string text)
    {
        var last = text.LastIndexOf('>');
        if (last < 0 || !text.Contains('<'))
        {
            return null;
        }

        var result = new StringBuilder(text.Length);
        for (var i = 0; i < text.Length; i++)
        {
            var end = text[i] == '<' && i + 1 < last && (char.IsLetter(text[i + 1]) || text[i + 1] is '/' or '!' or '?') ? text.IndexOf('>', i) : -1;
            if (end < 0)
            {
                result.Append(text[i]);
                continue;
            }

            var name = text.AsSpan(i + 1, end - i - 1).Trim('/');
            var length = name.IndexOfAnyExcept(TagNameCharacters);
            result.Append(Breaks.Contains((length < 0 ? name : name[..length]).ToString()) ? "\n" : string.Empty);
            i = end;
        }

        return result.ToString();
    }

    private static readonly System.Buffers.SearchValues<char> TagNameCharacters =
        System.Buffers.SearchValues.Create("abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789");
}
