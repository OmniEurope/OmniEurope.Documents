// SPDX-License-Identifier: EUPL-1.2

namespace LyraEuropa.Documents.Pdf.Text;

/// <summary>The glyphs of a compact (CFF) font: their names or their identifiers (CID), and the codes the font gives them.
/// A damaged font makes every member throw an <see cref="IndexOutOfRangeException"/> or an <see cref="ArgumentException"/>.</summary>
internal sealed class CompactGlyphs
{
    private const int StandardStrings = 391;
    private const int LastPredefinedSet = 2;

    private readonly byte[] _font;
    private readonly List<(int Start, int End)> _strings;
    private readonly Lazy<List<(int Start, int End)>> _outlines;
    private readonly Lazy<List<int>> _identifiers;
    private readonly List<int> _collection;
    private readonly int _charset;
    private readonly int _encoding;

    public CompactGlyphs(byte[] font)
    {
        _font = font;
        var at = (int)font[2];
        CompactFontIndex.Read(font, ref at);
        var tops = CompactFontIndex.Read(font, ref at);
        _strings = CompactFontIndex.Read(font, ref at);
        var top = CompactFontIndex.Operands(font, tops[0].Start, tops[0].End);
        int Offset(int key) => top.TryGetValue(key, out var operands) ? operands[^1] : 0;
        (_charset, _encoding, _collection) = (Offset(CompactFontIndex.Charset), Offset(CompactFontIndex.Encoding), top.GetValueOrDefault(CompactFontIndex.Collection) ?? []);
        IsKeyed = _collection.Count > 0;
        _outlines = new Lazy<List<(int Start, int End)>>(() =>
        {
            var start = Offset(CompactFontIndex.Outlines);
            return CompactFontIndex.Read(font, ref start);
        });
        _identifiers = new Lazy<List<int>>(Charset);
    }

    /// <summary>True when the glyphs have identifiers (CID) and no names.</summary>
    public bool IsKeyed { get; }

    /// <summary>True for the encoding of small capitals and old figures, which no text is read from.</summary>
    public bool IsExpert => _encoding == 1;

    /// <summary>False when the font lists its glyphs by one of the expert sets, not known here, or not in a way the format has.</summary>
    public bool IsListed => _charset > LastPredefinedSet ? _font[_charset] <= 2 : _charset == 0 && !IsKeyed;

    public int Count => _outlines.Value.Count;

    /// <summary>The identifier (CID) of a glyph of a font with identifiers.</summary>
    public int Cid(int glyph) => _identifiers.Value[glyph];

    /// <summary>The name of a glyph of a font with names.</summary>
    public string Name(int glyph) => Text(_identifiers.Value[glyph]);

    /// <summary>The names of the glyphs by code; null when the font uses one of the encodings of the format.</summary>
    public Dictionary<int, string>? Codes => _encoding < 2 ? null : Encoding().ToDictionary(c => c.Key, c => Text(c.Value));

    /// <summary>A copy of the font whose glyphs that are not in <paramref name="kept"/> draw nothing and have no name, nor any of
    /// the codes <paramref name="shown"/>.</summary>
    public byte[] Emptied(HashSet<int> kept, HashSet<int> shown)
    {
        var clean = (byte[])_font.Clone();
        var free = Enumerable.Range(0, 256).FirstOrDefault(c => !shown.Contains(c), -1);
        for (var glyph = 1; glyph < Count; glyph++)
        {
            if (kept.Contains(glyph))
            {
                continue;
            }

            // The operator that ends an outline, before any line of it.
            var (start, end) = _outlines.Value[glyph];
            clean.AsSpan(start, end - start).Fill(14);
            if (_charset > LastPredefinedSet && _font[_charset] == 0)
            {
                clean.AsSpan(_charset - 1 + (2 * glyph), 2).Clear();
            }

            if (free >= 0 && !IsKeyed && _encoding > 1 && (_font[_encoding] & 0x7F) == 0 && glyph <= _font[_encoding + 1])
            {
                clean[_encoding + 1 + glyph] = (byte)free;
            }
        }

        return clean;
    }

    /// <summary>The names the font itself gives some of its glyphs <paramref name="kept"/>, not those of the format.</summary>
    public IEnumerable<string> OwnNames(IEnumerable<int> kept) => Named(kept).Where(g => _identifiers.Value[g] >= StandardStrings).Select(Name).Distinct(StringComparer.Ordinal);

    private IEnumerable<int> Named(IEnumerable<int> glyphs) => IsKeyed || !IsListed ? [] : glyphs.Where(g => g > 0 && g < Count);

    /// <summary>Fills with signs, in a copy of the font, every text but the names of the glyphs <paramref name="kept"/> and what
    /// <paramref name="isKnown"/> accepts of the character collection: notices, names of the font, names of glyphs that are gone.</summary>
    public void ClearTexts(byte[] copy, IEnumerable<int> kept, Func<string, bool> isKnown)
    {
        var names = Named(kept).Select(Name).ToHashSet(StringComparer.Ordinal);
        foreach (var (start, end) in _strings.Where((_, i) => !names.Contains(Text(StandardStrings + i)) && !(_collection.Take(2).Contains(StandardStrings + i) && isKnown(Text(StandardStrings + i)))))
        {
            // No glyph kept may have the new name: viewers look for glyphs by name.
            var sign = ".-~!".FirstOrDefault(c => !names.Contains(new string(c, end - start)));
            copy.AsSpan(start, end - start).Fill((byte)(sign == '\0' ? ' ' : sign));
        }
    }

    private string Text(int sid) => sid < StandardStrings ? CffStandardStrings.Get(sid) ?? ".notdef"
        : sid - StandardStrings < _strings.Count ? System.Text.Encoding.Latin1.GetString(_font, _strings[sid - StandardStrings].Start, _strings[sid - StandardStrings].End - _strings[sid - StandardStrings].Start) : ".notdef";

    // The string identifier of the name of each glyph, or its own identifier.
    private List<int> Charset()
    {
        // The predefined sets number their first glyphs like the strings.
        if (_charset <= LastPredefinedSet)
        {
            return [.. Enumerable.Range(0, Count)];
        }

        var (sids, format, at) = (new List<int> { 0 }, _font[_charset], _charset + 1);
        while (sids.Count < Count)
        {
            var first = (_font[at] << 8) | _font[at + 1];
            at += 2;
            var left = format switch { 0 => 0, 1 => _font[at++], _ => (_font[at++] << 8) | _font[at++] };
            sids.AddRange(Enumerable.Range(first, left + 1));
        }

        return sids;
    }

    // Codes in the order of the glyphs, one by one or in ranges, then those that name a glyph again.
    private Dictionary<int, int> Encoding()
    {
        var (codes, format, at, glyph, sids) = (new Dictionary<int, int>(), _font[_encoding], _encoding + 2, 1, _identifiers.Value);
        for (var left = _font[_encoding + 1]; left > 0; left--)
        {
            int first = _font[at++];
            var last = (format & 0x7F) == 0 ? first : first + _font[at++];
            for (var code = first; code <= last && glyph < sids.Count; code++)
            {
                codes[code] = sids[glyph++];
            }
        }

        if ((format & 0x80) != 0)
        {
            for (var left = _font[at++]; left > 0; left--, at += 3)
            {
                codes[_font[at]] = (_font[at + 1] << 8) | _font[at + 2];
            }
        }

        return codes;
    }
}
