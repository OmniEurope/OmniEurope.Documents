// SPDX-License-Identifier: EUPL-1.2
using System.Text;

namespace LyraEuropa.Documents.Pdf.Editing;

/// <summary>
/// The text a redaction removed (and the text it was asked to remove), to recognise it where it is not drawn:
/// document information, metadata, notes, links, fields. A value carries removed text when it contains a removed
/// line, or one of its words of four letters or digits or more, whatever the case and the spaces; a shorter line
/// is recognised only when it is the whole value, for it would be found everywhere.
/// </summary>
internal sealed class RemovedText(Func<string, bool>? target)
{
    private const int MinimumLength = 4;
    private readonly StringBuilder _text = new();
    private (double X, double Y)? _end;
    private (HashSet<string> Lines, HashSet<string> Words, HashSet<string> Short)? _index;

    /// <summary>Adds a glyph drawn from <paramref name="start"/> to <paramref name="end"/> at a size of
    /// <paramref name="size"/>: a glyph away from the end of the last one starts a word, or a line when it is far.</summary>
    public void AddGlyph(string text, (double X, double Y) start, (double X, double Y) end, double size)
    {
        if (_end is { } last)
        {
            var gap = Math.Sqrt(((start.X - last.X) * (start.X - last.X)) + ((start.Y - last.Y) * (start.Y - last.Y)));
            _text.Append(gap > size ? "\n" : gap > 0.2 * size ? " " : string.Empty);
        }

        _text.Append(text);
        _end = end;
        _index = null;
    }

    /// <summary>Adds a text that was not drawn glyph by glyph: a note, a field value.</summary>
    public void Add(string text)
    {
        _text.Append('\n').Append(text).Append('\n');
        _end = null;
        _index = null;
    }

    /// <summary>Whether the value contains the text the redaction was asked to remove, when it was given a text.</summary>
    public bool IsTargetedIn(string value) => target is not null && target(value);

    /// <summary>Whether the value carries text that was removed, or that was to be.</summary>
    public bool IsIn(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        var (lines, words, small) = _index ??= Index();
        return IsTargetedIn(value) || (lines.Count + small.Count > 0 && Carries(value, lines, words, small));
    }

    private static bool Carries(string value, HashSet<string> lines, HashSet<string> words, HashSet<string> small)
    {
        var compact = Compact(value);
        return small.Contains(compact) || Words(value).Any(words.Contains) || lines.Any(l => compact.Contains(l, StringComparison.Ordinal));
    }

    private (HashSet<string> Lines, HashSet<string> Words, HashSet<string> Short) Index()
    {
        var all = _text.ToString();
        var lines = all.Split('\n').Select(Compact).Where(l => l.Length > 0).ToHashSet(StringComparer.Ordinal);
        var words = Words(all).Where(w => w.Length >= MinimumLength).ToHashSet(StringComparer.Ordinal);
        var small = lines.Where(l => l.Length < MinimumLength).ToHashSet(StringComparer.Ordinal);

        lines.RemoveWhere(l => l.Length < MinimumLength);
        return (lines, words, small);
    }

    /// <summary>The text without its white space, in lower case, its Latin ligatures spelled out.</summary>
    private static string Compact(string text) => WithoutSpaces(Spelled(text)).ToLowerInvariant();

    /// <summary>The text without its white space.</summary>
    public static string WithoutSpaces(string text)
    {
        var kept = new StringBuilder(text.Length);
        foreach (var c in text)
        {
            if (!char.IsWhiteSpace(c))
            {
                kept.Append(c);
            }
        }

        return kept.ToString();
    }

    private static IEnumerable<string> Words(string text)
    {
        var word = new StringBuilder();
        foreach (var c in Spelled(text).ToLowerInvariant())
        {
            if (char.IsLetterOrDigit(c))
            {
                word.Append(c);
            }
            else if (word.Length > 0)
            {
                yield return word.ToString();
                word.Clear();
            }
        }

        if (word.Length > 0)
        {
            yield return word.ToString();
        }
    }

    private static string Spelled(string text) => text.AsSpan().ContainsAnyInRange('\uFB00', '\uFB06')
        ? text.Replace("\uFB00", "ff", StringComparison.Ordinal).Replace("\uFB01", "fi", StringComparison.Ordinal).Replace("\uFB02", "fl", StringComparison.Ordinal)
            .Replace("\uFB03", "ffi", StringComparison.Ordinal).Replace("\uFB04", "ffl", StringComparison.Ordinal).Replace("\uFB05", "st", StringComparison.Ordinal).Replace("\uFB06", "st", StringComparison.Ordinal)
        : text;
}
