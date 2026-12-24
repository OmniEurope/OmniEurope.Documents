// SPDX-License-Identifier: EUPL-1.2
using System.Text;
using LyraEuropa.Documents.Pdf.Objects;
using LyraEuropa.Documents.Pdf.Reading;

namespace LyraEuropa.Documents.Pdf.Text;

/// <summary>
/// A CMap: how a byte string splits into codes (code space ranges) and what each code means, either a CID
/// (encoding CMaps) or Unicode text (ToUnicode CMaps, bfchar and bfrange). The predefined Identity-H/V
/// CMaps are two-byte identities.
/// </summary>
internal sealed class PdfCMap
{
    private readonly List<(int Length, uint Low, uint High)> _codeSpaces = [];
    private readonly Dictionary<uint, (string Text, int Length)> _unicode = [];
    private readonly List<CidRange> _cidRanges = [];
    private readonly List<CidRange> _undefinedRanges = [];
    private bool _isIdentity;

    public static PdfCMap Identity { get; } = CreateIdentity();

    /// <summary>True when the CMap says its text is written from top to bottom (WMode 1).</summary>
    public bool IsVertical { get; private set; }

    /// <summary>False for a map that does not say how a string splits into codes.</summary>
    public bool HasCodeSpaces => _codeSpaces.Count > 0;

    /// <summary>How long the codes of each range are, in bytes, with the ends of the range.</summary>
    public IReadOnlyList<(int Length, uint Low, uint High)> CodeSpaces => _codeSpaces;

    /// <summary>The glyph identifiers of the codes, in the order of the file: a range replaces what those before it say.</summary>
    public IReadOnlyList<CidRange> Ranges => _cidRanges;

    /// <summary>The one identifier drawn for all the codes of a range that nothing else maps.</summary>
    public IReadOnlyList<CidRange> UndefinedRanges => _undefinedRanges;

    /// <summary>The name of the map this one completes, when its content is not known here (empty when it has no name);
    /// null when this map says everything.</summary>
    public string? Base { get; private set; }

    public static PdfCMap Parse(byte[] data)
    {
        var cmap = new PdfCMap();
        var lexer = new PdfLexer(data);
        var operands = new List<PdfToken>();
        var guard = 0;
        while (guard++ < 5_000_000)
        {
            var token = lexer.Next();
            if (token.Kind == PdfTokenKind.End)
            {
                break;
            }

            if (token.Kind == PdfTokenKind.Keyword)
            {
                cmap.Apply(token.Text, lexer, operands);
                operands.Clear();
                continue;
            }

            operands.Add(token);
            if (operands.Count > 8)
            {
                operands.RemoveAt(0);
            }
        }

        return cmap;
    }

    /// <summary>Splits <paramref name="bytes"/> into codes using the code space ranges (one byte when none).</summary>
    public IEnumerable<(uint Code, int Length)> Codes(byte[] bytes)
    {
        var i = 0;
        while (i < bytes.Length)
        {
            var length = MatchLength(bytes, i);
            uint code = 0;
            for (var k = 0; k < length && i + k < bytes.Length; k++)
            {
                code = (code << 8) | bytes[i + k];
            }

            yield return (code, length);
            i += length;
        }
    }

    /// <summary>Every text a code is mapped to.</summary>
    public IEnumerable<string> Texts => _unicode.Values.Select(u => u.Text);

    public string? ToUnicode(uint code) => _unicode.TryGetValue(code, out var entry) ? entry.Text : null;

    /// <summary>How many bytes the map writes a code with where it gives its text, 0 when it does not.</summary>
    public int TextCodeLength(uint code) => _unicode.TryGetValue(code, out var entry) ? entry.Length : 0;

    /// <summary>The glyph identifier of a code, the code itself when the map gives none.</summary>
    public int ToCid(uint code, int length = 0) => MappedCid(code, length) ?? (int)code;

    /// <summary>The glyph identifier the map gives a code of <paramref name="length"/> bytes, null when it gives none.
    /// A range written with codes of another length answers when no other does.</summary>
    public int? MappedCid(uint code, int length)
    {
        int? other = null;
        for (var i = _cidRanges.Count - 1; i >= 0; i--)
        {
            if (!_cidRanges[i].Holds(code))
            {
                continue;
            }

            if (length == 0 || _cidRanges[i].Length == length)
            {
                return _cidRanges[i].Of(code);
            }

            other ??= _cidRanges[i].Of(code);
        }

        return other ?? (_isIdentity && length is 0 or 2 ? (int)code : _undefinedRanges.FindLast(r => r.Holds(code))?.Cid);
    }

    /// <summary>The glyph identifier of a code when no reader of the map can find another; null when it is a guess.</summary>
    public int? KnownCid(uint code, int length)
    {
        var cid = MappedCid(code, length);
        if (Base is not null || !HasCodeSpaces || cid is null or < 0 or > 0xFFFF)
        {
            return null;
        }

        var (ranges, undefined) = (_cidRanges.Where(r => r.Holds(code)).ToList(), _undefinedRanges.Where(r => r.Holds(code)));
        return ranges.TrueForAll(r => r.Length == length && r.Of(code) == cid) && (ranges.Count > 0 || (_isIdentity && length == 2) || undefined.All(r => r.Length == length && r.Cid == cid)) ? cid : null;
    }

    /// <summary>Completes the map with the one it is built on.</summary>
    public void Extend(PdfCMap parent)
    {
        _codeSpaces.InsertRange(0, parent._codeSpaces);
        _cidRanges.InsertRange(0, parent._cidRanges);
        _undefinedRanges.InsertRange(0, parent._undefinedRanges);
        foreach (var (code, entry) in parent._unicode)
        {
            _unicode.TryAdd(code, entry);
        }

        (_isIdentity, IsVertical, Base) = (_isIdentity || parent._isIdentity, IsVertical || parent.IsVertical, parent.Base);
    }

    /// <summary>Completes the map with one that has a name of the format; only the identity is known here.</summary>
    public void Extend(string name)
    {
        if (name is not ("Identity-H" or "Identity-V"))
        {
            Base = name;
            return;
        }

        if (!_isIdentity)
        {
            _codeSpaces.Add((2, 0, 0xFFFF));
        }

        (_isIdentity, IsVertical) = (true, IsVertical || name == "Identity-V");
    }

    private int MatchLength(byte[] bytes, int position)
    {
        if (_codeSpaces.Count == 0)
        {
            return 1;
        }

        for (var length = 1; length <= 4; length++)
        {
            if (position + length > bytes.Length)
            {
                break;
            }

            uint code = 0;
            for (var k = 0; k < length; k++)
            {
                code = (code << 8) | bytes[position + k];
            }

            if (_codeSpaces.Exists(s => s.Length == length && code >= s.Low && code <= s.High))
            {
                return length;
            }
        }

        return _codeSpaces.Min(s => s.Length);
    }

    private void Apply(string keyword, PdfLexer lexer, List<PdfToken> operands)
    {
        switch (keyword)
        {
            case "begincodespacerange":
                // A code is one to four bytes (ISO 32000-1 §9.7.6.2): an empty range would never advance along the text.
                ReadPairs(lexer, "endcodespacerange", (low, high, _) =>
                {
                    if (low.Length is >= 1 and <= 4)
                    {
                        _codeSpaces.Add((low.Length, Code(low), Code(high)));
                    }
                }, 2);
                break;
            case "beginbfchar":
                ReadPairs(lexer, "endbfchar", (source, target, _) => _unicode[Code(source)] = (Utf16(target), source.Length), 2);
                break;
            case "beginbfrange":
                ReadRanges(lexer);
                break;
            case "begincidchar":
                ReadPairs(lexer, "endcidchar", (source, _, cid) => _cidRanges.Add(new CidRange(source.Length, Code(source), Code(source), cid)), 2);
                break;
            case "begincidrange":
                ReadPairs(lexer, "endcidrange", (low, high, cid) => _cidRanges.Add(new CidRange(low.Length, Code(low), Code(high), cid)), 3);
                break;
            case "beginnotdefchar":
                ReadPairs(lexer, "endnotdefchar", (source, _, cid) => _undefinedRanges.Add(new CidRange(source.Length, Code(source), Code(source), cid)), 2);
                break;
            case "beginnotdefrange":
                ReadPairs(lexer, "endnotdefrange", (low, high, cid) => _undefinedRanges.Add(new CidRange(low.Length, Code(low), Code(high), cid)), 3);
                break;
            default:
                ApplySetting(keyword, operands);
                break;
        }
    }

    private void ApplySetting(string keyword, List<PdfToken> operands)
    {
        switch (keyword)
        {
            case "usecmap" when operands.Count > 0 && operands[^1].Value is PdfName { Value: var name }:
                Extend(name);
                break;
            case "def" when operands.Count >= 2 && operands[^2].Value is PdfName { Value: "WMode" } && operands[^1].Value is PdfNumber mode:
                IsVertical = mode.IntValue == 1;
                break;
        }
    }

    // Reads groups of 2 (code, value) or 3 (low, high, cid) operands until the end keyword.
    private static void ReadPairs(PdfLexer lexer, string end, Action<byte[], byte[], int> add, int arity)
    {
        var group = new List<PdfToken>(arity);
        while (true)
        {
            var token = lexer.Next();
            if (token.Kind == PdfTokenKind.End || token.Text == end)
            {
                return;
            }

            group.Add(token);
            if (group.Count < arity)
            {
                continue;
            }

            var first = Bytes(group[0]);
            var second = Bytes(group[1]);
            var number = group[^1].Value is PdfNumber n ? n.IntValue : 0;
            if (first is not null && (second is not null || arity == 2 && group[1].Value is PdfNumber))
            {
                add(first, second ?? [], number);
            }

            group.Clear();
        }
    }

    private void ReadRanges(PdfLexer lexer)
    {
        while (true)
        {
            var low = lexer.Next();
            if (low.Kind == PdfTokenKind.End || low.Text == "endbfrange")
            {
                return;
            }

            var high = lexer.Next();
            var target = lexer.Next();
            if (Bytes(low) is not { } lowBytes || Bytes(high) is not { } highBytes)
            {
                continue;
            }

            // How many codes, not the last one: the code after 0xFFFFFFFF is 0. A range whose ends are inverted has none.
            var (from, to) = (Code(lowBytes), Code(highBytes));
            var count = to < from ? 0 : Math.Min(to - from, 0xFFFF) + 1;
            if (target.Kind == PdfTokenKind.ArrayStart)
            {
                ReadRangeArray(lexer, from, count, lowBytes.Length);
            }
            else if (Bytes(target) is { Length: > 0 } start)
            {
                for (uint i = 0; i < count; i++)
                {
                    _unicode[from + i] = (Utf16(Increment(start, i)), lowBytes.Length);
                }
            }
        }
    }

    // <low> <high> [<text> <text> ...]: one destination string per code.
    private void ReadRangeArray(PdfLexer lexer, uint from, uint count, int length)
    {
        for (uint i = 0; ; i++)
        {
            var item = lexer.Next();
            if (item.Kind is PdfTokenKind.ArrayEnd or PdfTokenKind.End)
            {
                return;
            }

            if (Bytes(item) is { } text && i < count)
            {
                _unicode[from + i] = (Utf16(text), length);
            }
        }
    }

    // <low> <high> <start>: the destination bytes plus the code's offset in the range, carried big-endian.
    private static byte[] Increment(byte[] start, uint add)
    {
        var value = (byte[])start.Clone();
        for (var k = value.Length - 1; k >= 0 && add > 0; k--)
        {
            var sum = value[k] + (add & 0xFF);
            value[k] = (byte)sum;
            add = (add >> 8) + (sum >> 8);
        }

        return value;
    }

    private static byte[]? Bytes(PdfToken token) => token.Value is PdfString s ? s.Bytes : null;

    private static uint Code(byte[] bytes)
    {
        uint code = 0;
        foreach (var b in bytes.Take(4))
        {
            code = (code << 8) | b;
        }

        return code;
    }

    private static string Utf16(byte[] bytes) =>
        bytes.Length == 1 ? ((char)bytes[0]).ToString() : Encoding.BigEndianUnicode.GetString(bytes, 0, bytes.Length & ~1);

    private static PdfCMap CreateIdentity()
    {
        var cmap = new PdfCMap();
        cmap.Extend("Identity-H");
        return cmap;
    }
}

/// <summary>Codes of a map, written with <paramref name="Length"/> bytes, and the glyph identifier of the first one.</summary>
internal sealed record CidRange(int Length, uint Low, uint High, int Cid)
{
    public bool Holds(uint code) => code >= Low && code <= High;

    public int Of(uint code) => unchecked(Cid + (int)(code - Low));
}
