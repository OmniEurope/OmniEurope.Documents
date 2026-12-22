// SPDX-License-Identifier: EUPL-1.2
using System.Text;

namespace LyraEuropa.Documents.Pdf.Editing;

/// <summary>How sure it is that a value repeats removed text.</summary>
internal enum RemovedTextMatch
{
    /// <summary>It does not.</summary>
    None,

    /// <summary>It resembles it: a short word, a word inside a longer one, the same word without its accents.</summary>
    Similar,

    /// <summary>It does: a removed line, one of its words, or the text the redaction was asked to remove.</summary>
    Certain,
}

/// <summary>
/// The text a redaction removed (and the text it was asked to remove), to recognise it where it is not drawn:
/// document information, metadata, notes, links, fields, scripts. A value is read as it is and decoded
/// (<see cref="RedactionTextForms"/>), whatever the case. It repeats removed text when it contains a removed line of
/// four characters or more, spaces aside, or one of its words of four letters or digits or more. It resembles it when
/// it contains a removed word of five or more inside a longer one (of four when it has a capital or a digit and is no
/// common word), a shorter word that is a line of its own or, in a longer line, that has a capital or three digits and
/// is no common word, the same words without their accents, the last eight digits of a longer number, or a line from
/// right to left. The letters drawn are read in the order they were drawn in and in reading order (<see cref="RemovedGlyphs"/>).
/// </summary>
internal sealed class RemovedText(RedactionTarget? target)
{
    private readonly RemovedTextIndex _drawn = new();
    private readonly RemovedTextIndex _hints = new();
    private readonly RemovedTextIndex _authors = new();
    private readonly StringBuilder _line = new();
    private readonly RemovedGlyphs _glyphs = new();
    private (double X, double Y)? _end;

    /// <summary>Adds a glyph drawn from <paramref name="start"/> to <paramref name="end"/> at a size of
    /// <paramref name="size"/>: a glyph away from the end of the last one starts a word, or a line when it is far.</summary>
    public void AddGlyph(string text, (double X, double Y) start, (double X, double Y) end, double size)
    {
        _glyphs.Add(text, start, end, size);
        if (_end is { } last)
        {
            var gap = Math.Sqrt(((start.X - last.X) * (start.X - last.X)) + ((start.Y - last.Y) * (start.Y - last.Y)));
            if (gap > size)
            {
                EndLine();
            }
            else if (gap > 0.2 * size)
            {
                _line.Append(' ');
            }
        }

        _line.Append(text);
        _end = end;
    }

    /// <summary>Ends a page or a drawing: the letters added since the last one are read again in reading order, for
    /// what the order they were drawn in, or the room between them, does not tell.</summary>
    public void EndPage()
    {
        EndLine();
        foreach (var line in _glyphs.TakeLines())
        {
            _drawn.Add(line);

            // The same line from right to left, as some programs draw and store it.
            _hints.AddLine(new string([.. line.Reverse()]));
        }
    }

    /// <summary>Whether the text of a page may hold the text asked for in another spelling, or cut in pieces.</summary>
    /// <exception cref="System.Text.RegularExpressions.RegexMatchTimeoutException">The pattern took longer than its limit.</exception>
    public bool IsResembledIn(string page) => target?.Resembles(page) == true;

    /// <summary>Whether the text shown at another place shows again what an area removed: one of its telling words, one of its
    /// numbers, or a line of eight characters or more (<see cref="RemovedTextIndex.IsShownIn"/> and <see cref="RemovedNumbers"/> say
    /// which count). Numbers of one to three digits, years and numbers of four digits beside others are left out: they are on
    /// most pages. What was asked for by its text is looked for on the pages already (<see cref="IsTargetedIn"/>).</summary>
    public bool IsShownIn(string text)
    {
        EndPage();
        return target is null && !_drawn.IsEmpty && _drawn.IsShownIn(new RemovedTextIndex.Value(RedactionTextForms.Fold(text)));
    }

    /// <summary>Adds a text that was not drawn glyph by glyph: a note, a field value.</summary>
    public void Add(string text)
    {
        EndLine();
        AddTo(_drawn, text);
    }

    /// <summary>Adds a text that left with what was removed without being what an area showed (the replacement text
    /// of a whole paragraph, the subject of a note): what repeats it only resembles removed text.</summary>
    public void AddHint(string text) => AddTo(_hints, text);

    /// <summary>Adds the target of a removed link, looked for as a whole: its words are those of many others.</summary>
    public void AddLink(string target) => _hints.AddLine(target);

    /// <summary>Adds the author of a removed note, whose other notes and documents are not reported for it.</summary>
    public void AddAuthor(string text) => AddTo(_authors, text);

    /// <summary>Whether any text was removed or asked for.</summary>
    public bool IsEmpty => target is null && _line.Length == 0 && _drawn.IsEmpty && _hints.IsEmpty && _authors.IsEmpty;

    /// <summary>Whether the text of a page contains the text the redaction was asked to remove, when it was given a text.</summary>
    /// <exception cref="System.Text.RegularExpressions.RegexMatchTimeoutException">The pattern took longer than its limit.</exception>
    public bool IsTargetedIn(string page) => target?.IsInPage(page) == true;

    /// <summary>How the value repeats text that was removed, or that was to be; <paramref name="names"/> is true for the
    /// name of an author.</summary>
    /// <exception cref="System.Text.RegularExpressions.RegexMatchTimeoutException">The pattern took longer than its limit.</exception>
    public RemovedTextMatch Find(string value, bool names = false)
    {
        EndPage();
        if (string.IsNullOrWhiteSpace(value) || IsEmpty)
        {
            return RemovedTextMatch.None;
        }

        var found = RemovedTextMatch.None;
        foreach (var form in RedactionTextForms.Decoded(value))
        {
            if (target?.IsIn(form) == true)
            {
                return RemovedTextMatch.Certain;
            }

            var read = new RemovedTextIndex.Value(RedactionTextForms.Fold(form));
            var match = _drawn.Find(read);
            if (match == RemovedTextMatch.Certain)
            {
                return match;
            }

            if (match != RemovedTextMatch.None || target?.Resembles(form) == true || _hints.Find(read) != RemovedTextMatch.None || (!names && _authors.Find(read) != RemovedTextMatch.None))
            {
                found = RemovedTextMatch.Similar;
            }
        }

        return found;
    }

    private void EndLine()
    {
        if (_line.Length > 0)
        {
            _drawn.Add(_line.ToString());
            _line.Clear();
        }

        _end = null;
    }

    private static void AddTo(RemovedTextIndex index, string text)
    {
        foreach (var line in text.Split('\n', '\r'))
        {
            index.Add(line);
        }
    }
}
