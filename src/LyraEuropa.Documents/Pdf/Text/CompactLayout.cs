// SPDX-License-Identifier: EUPL-1.2

namespace LyraEuropa.Documents.Pdf.Text;

/// <summary>Where each part of a compact (CFF) font is: what no part holds is nothing a viewer reads. A damaged font, or one that
/// leads to a part of an unknown kind, makes the constructor throw an <see cref="IndexOutOfRangeException"/> or an
/// <see cref="ArgumentException"/>.</summary>
internal sealed class CompactLayout
{
    private const int Header = 4;
    private const int LastPredefinedSet = 2;
    private const int LastPredefinedEncoding = 1;

    private readonly byte[] _font;
    private readonly bool[] _isRead;
    private readonly List<List<(int Start, int End)>> _subroutines = [];
    private readonly List<int>? _choices;

    public CompactLayout(byte[] font)
    {
        (_font, _isRead) = (font, new bool[font.Length]);
        Take(0, Header);
        var at = (int)font[2];
        Names = Index(ref at);
        var tops = Index(ref at);
        Index(ref at);
        Shared = Index(ref at);
        var top = CompactFontIndex.Operands(font, tops[0].Start, tops[0].End);
        IsKeyed = top.ContainsKey(CompactFontIndex.Collection);
        IsForeign = top.TryGetValue(CompactFontIndex.OutlineKind, out var kind) && kind is not [.., 2];
        Outlines = IndexAt(top.TryGetValue(CompactFontIndex.Outlines, out var outlines) ? outlines[^1] : throw new ArgumentException("A compact font has no glyphs.", nameof(font)));
        TakeCharset(Offset(top, CompactFontIndex.Charset));
        if (!IsKeyed)
        {
            TakeEncoding(Offset(top, CompactFontIndex.Encoding));
        }

        if (IsKeyed && top.TryGetValue(CompactFontIndex.Fonts, out var fonts))
        {
            IndexAt(fonts[^1]).ForEach(f => _subroutines.Add(Subroutines(CompactFontIndex.Operands(font, f.Start, f.End))));
            _choices = top.TryGetValue(CompactFontIndex.Choices, out var choices) ? Choices(choices[^1]) : null;
        }
        else
        {
            _subroutines.Add(Subroutines(top));
        }
    }

    /// <summary>The names of the fonts of the file.</summary>
    public IReadOnlyList<(int Start, int End)> Names { get; }

    /// <summary>The subroutines every glyph may call.</summary>
    public IReadOnlyList<(int Start, int End)> Shared { get; }

    /// <summary>The program that draws each glyph.</summary>
    public IReadOnlyList<(int Start, int End)> Outlines { get; }

    /// <summary>True when the glyphs have identifiers (CID) and no names.</summary>
    public bool IsKeyed { get; }

    /// <summary>True when the glyphs are drawn by programs of another kind than those of the format.</summary>
    public bool IsForeign { get; }

    /// <summary>The subroutines a glyph calls beside the shared ones.</summary>
    public IReadOnlyList<(int Start, int End)> Own(int glyph) => _subroutines[_choices?[glyph] ?? 0];

    /// <summary>Clears in a copy of the font the bytes that no part holds, and cuts those after the last part.</summary>
    public byte[] Cleaned(byte[] copy)
    {
        for (var at = 0; at < copy.Length; at++)
        {
            copy[at] = _isRead[at] ? copy[at] : (byte)0;
        }

        return copy[..(Array.LastIndexOf(_isRead, true) + 1)];
    }

    private static int Offset(Dictionary<int, List<int>> dictionary, int key) => dictionary.TryGetValue(key, out var operands) ? operands[^1] : 0;

    private void Take(int start, int end) => _isRead.AsSpan(start, end - start).Fill(true);

    private List<(int Start, int End)> IndexAt(int offset) => Index(ref offset);

    private List<(int Start, int End)> Index(ref int at)
    {
        var start = at;
        var entries = CompactFontIndex.Read(_font, ref at);
        Take(start, start + 2 + (entries.Count == 0 ? 0 : 1 + ((entries.Count + 1) * _font[start + 2])));
        entries.ForEach(e => Take(e.Start, e.End));
        return entries;
    }

    private List<(int Start, int End)> Subroutines(Dictionary<int, List<int>> dictionary)
    {
        if (!dictionary.TryGetValue(CompactFontIndex.Private, out var place))
        {
            return [];
        }

        var (offset, end) = (place[^1], place[^1] + place[^2]);
        Take(offset, end);
        return CompactFontIndex.Operands(_font, offset, end).TryGetValue(CompactFontIndex.Subroutines, out var subroutines) ? IndexAt(offset + subroutines[^1]) : [];
    }

    // The name or the identifier of each glyph but the first, one by one or in ranges.
    private void TakeCharset(int offset)
    {
        if (offset <= LastPredefinedSet)
        {
            return;
        }

        var (format, at) = (_font[offset], offset + 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(format, 2);
        for (var glyph = 1; glyph < Outlines.Count; glyph++)
        {
            glyph += format switch { 0 => 0, 1 => _font[at + 2], _ => Card(at + 2) };
            at += 2 + format;
        }

        Take(offset, at);
    }

    private void TakeEncoding(int offset)
    {
        if (offset <= LastPredefinedEncoding)
        {
            return;
        }

        var end = offset + 2 + (_font[offset + 1] * ((_font[offset] & 0x7F) == 0 ? 1 : 2));
        Take(offset, (_font[offset] & 0x80) == 0 ? end : end + 1 + (3 * _font[end]));
    }

    // Which private part each glyph uses, one by one or in ranges.
    private List<int> Choices(int offset)
    {
        if (_font[offset] == 0)
        {
            Take(offset, offset + 1 + Outlines.Count);
            return [.. Outlines.Select((_, glyph) => (int)_font[offset + 1 + glyph])];
        }

        ArgumentOutOfRangeException.ThrowIfNotEqual(_font[offset], (byte)3);
        var (count, choices) = (Card(offset + 1), new List<int>());
        Take(offset, offset + 5 + (3 * count));
        for (var at = offset + 3; at < offset + 3 + (3 * count); at += 3)
        {
            choices.AddRange(Enumerable.Repeat((int)_font[at + 2], Math.Max(0, Card(at + 3) - choices.Count)));
        }

        return choices;
    }

    private int Card(int at) => (_font[at] << 8) | _font[at + 1];
}
