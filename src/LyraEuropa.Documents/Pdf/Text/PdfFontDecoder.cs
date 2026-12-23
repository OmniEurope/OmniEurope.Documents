// SPDX-License-Identifier: EUPL-1.2
using LyraEuropa.Documents.Fonts;
using LyraEuropa.Documents.Pdf.Objects;
using LyraEuropa.Documents.Pdf.Reading;

namespace LyraEuropa.Documents.Pdf.Text;

/// <summary>In a font written from top to bottom, how far a glyph moves down the line (negative) and where its own origin
/// lies from the point of the line it hangs from, per unit of font size.</summary>
internal sealed record VerticalMetrics(double Down, double OriginX, double OriginY);

/// <summary>One code of a shown string: its text, its advance in text space (per unit of font size) and
/// whether it is the single-byte space that word spacing applies to.</summary>
internal readonly record struct DecodedGlyph(string Text, double Advance, bool IsWordSpace, uint Code, int Length = 1)
{
    /// <summary>How the glyph hangs from the line in a font written from top to bottom; null in any other font.</summary>
    public VerticalMetrics? Vertical { get; init; }

    /// <summary>The matrix that draws the glyph (its space has a unit of one font size), and the move to the next one
    /// (ISO 32000-1 §9.4.4), along the line whatever the writing mode.</summary>
    public (Matrix Trm, double Advance) Place(double fontSize, double charSpacing, double wordSpacing, double horizontalScale, double rise, Matrix tm, Matrix ctm)
    {
        var spacing = charSpacing + (IsWordSpace ? wordSpacing : 0);
        var trm = new Matrix(fontSize * horizontalScale, 0, 0, fontSize, 0, rise).Multiply(tm).Multiply(ctm);
        return Vertical is { } v
            ? (new Matrix(1, 0, 0, 1, -v.OriginX, -v.OriginY).Multiply(trm), (v.Down * fontSize) + spacing)
            : (trm, ((Advance * fontSize) + spacing) * horizontalScale);
    }
}

/// <summary>
/// Turns the bytes of a text-showing operator into glyphs for one font resource: code splitting (one byte
/// for simple fonts, the encoding CMap for Type0), Unicode (ToUnicode first, else the encoding and its
/// Differences through glyph names), and advances (Widths, W/DW, Type 3 FontMatrix, else the metrics of the
/// metric-compatible bundled face for the 14 standard fonts).
/// </summary>
internal sealed class PdfFontDecoder
{
    private readonly PdfCMap? _encoding;
    private readonly PdfCMap? _toUnicode;
    private readonly string?[]? _simpleTable;
    private readonly Dictionary<int, double> _widths = [];
    private readonly double _defaultWidth;
    private readonly double _scale = 0.001;
    private readonly TrueTypeFont? _standardMetrics;
    private readonly bool _ucs2Encoding;
    private readonly bool _isSymbol;
    private readonly bool _isGuessed;
    private readonly (double Origin, double Down) _defaultVertical;
    private readonly Dictionary<int, VerticalMetrics> _verticals = [];
    private readonly Dictionary<int, string> _names = [];
    private readonly Dictionary<int, string> _builtIn = [];
    private readonly bool _isEmbedded;
    private readonly bool _isKnownMap;
    private readonly Lazy<int> _spaces;
    private readonly Lazy<(double X0, double Y0, double X1, double Y1)?>? _glyphBounds;

    public PdfFontDecoder(PdfObjectStore store, PdfDictionary font)
    {
        Dictionary = font;
        var subtype = store.Get(font, "Subtype") is PdfName s ? s.Value : "Type1";
        BaseFont = store.Get(font, "BaseFont") is PdfName b ? b.Value : subtype;
        IsComposite = subtype == "Type0";
        _spaces = new Lazy<int>(() => _toUnicode?.Texts.Count(t => t == " ") ?? 0);
        _toUnicode = Map(store, store.Get(font, "ToUnicode"));
        if (IsComposite)
        {
            var encoding = store.Get(font, "Encoding");
            _ucs2Encoding = IsUnicode(encoding);
            (_encoding, _isKnownMap) = CodeMap(store, encoding);
            var descendant = store.Get<PdfArray>(font, "DescendantFonts") is { Count: > 0 } array ? store.Resolve(array[0]) as PdfDictionary : null;
            _defaultWidth = store.Number(descendant, "DW", 1000);
            ReadCidWidths(store, store.Get<PdfArray>(descendant, "W"));
            IsVertical = RunsDown(store, encoding, _encoding);
            IsPlaced = Places(store, encoding, descendant);
            if (IsVertical)
            {
                _defaultVertical = DefaultVertical(store, descendant);
                ReadVerticals(store, store.Get<PdfArray>(descendant, "W2"));
            }

            Descriptor = store.Get<PdfDictionary>(descendant, "FontDescriptor");
        }
        else
        {
            Descriptor = store.Get<PdfDictionary>(font, "FontDescriptor");
            var isUnknown = false;
            _builtIn = (store.Get(font, "Encoding") is PdfName ? null : EmbeddedEncoding.Read(store, font, out isUnknown)) ?? _builtIn;
            _simpleTable = SimpleEncoding(store, font, subtype, _builtIn, _names);
            ReadSimpleWidths(store, font);
            _defaultWidth = store.Number(Descriptor, "MissingWidth", 0);
            IsType3 = subtype == "Type3";
            NameDrawings(store, store.Get(font, "Encoding"), store.Get<PdfDictionary>(font, "CharProcs"));
            _scale = IsType3 ? Type3Scale(store, font) : _scale;
            _glyphBounds = new Lazy<(double, double, double, double)?>(() => Type3Bounds(store, font, IsType3));

            if (store.Get(font, "Widths") is null)
            {
                _standardMetrics = StandardFace(BaseFont);
            }

            _isSymbol = SymbolFonts.Any(name => BaseFont.Contains(name, StringComparison.OrdinalIgnoreCase));
            _isGuessed = isUnknown || HasCodesOfItsOwn(store, font, Descriptor);
        }

        _isEmbedded = Array.Exists(ProgramKeys, key => store.Get(Descriptor, key) is PdfStream);
        Ascent = Math.Clamp(store.Number(Descriptor, "Ascent", 750) / 1000, 0.3, 1.5);
        Descent = Math.Clamp(store.Number(Descriptor, "Descent", -250) / 1000, -0.8, 0);
    }

    private const int LongestChain = 8;

    private static readonly string[] ProgramKeys = ["FontFile", "FontFile2", "FontFile3"];

    private bool Places(PdfObjectStore store, PdfObject? encoding, PdfDictionary? descendant) =>
        encoding is PdfName name ? IsIdentity(name) || (_ucs2Encoding && !HasMetrics(store, descendant)) : _encoding is { HasCodeSpaces: true, Base: null };

    // The map from codes to glyphs, and whether it is that of the file: any other is taken for the identity.
    private static (PdfCMap Map, bool IsKnown) CodeMap(PdfObjectStore store, PdfObject? encoding) =>
        Map(store, encoding) is { } map ? (map, true) : (PdfCMap.Identity, encoding is PdfName { Value: "Identity-H" or "Identity-V" });

    // A map may complete another one, given by its name or in the file.
    private static PdfCMap? Map(PdfObjectStore store, PdfObject? value, int depth = 0)
    {
        if (value is not PdfStream stream || Safe(() => PdfCMap.Parse(store.DecodeBytes(stream))) is not { } map)
        {
            return null;
        }

        switch (store.Get(stream, "UseCMap"))
        {
            case PdfStream parent when depth < LongestChain && Map(store, parent, depth + 1) is { } read:
                map.Extend(read);
                break;
            case PdfName name:
                map.Extend(name.Value);
                break;
            case PdfStream:
                map.Extend(string.Empty);
                break;
        }

        return map;
    }

    // A drawing without a code of its own is that of the letter it is named after in the base encoding.
    private void NameDrawings(PdfObjectStore store, PdfObject? encoding, PdfDictionary? procedures)
    {
        if (!IsType3 || (encoding is PdfDictionary dictionary ? store.Get(dictionary, "BaseEncoding") : encoding) is not PdfName)
        {
            return;
        }

        foreach (var (name, _) in procedures?.Entries ?? [])
        {
            var text = GlyphNames.ToUnicode(name);
            for (var code = 0; code < 256 && text is not null; code++)
            {
                if (_simpleTable![code] == text)
                {
                    _names.TryAdd(code, name);
                }
            }
        }
    }

    private static bool IsUnicode(PdfObject? encoding) =>
        encoding is PdfName name && (name.Value.Contains("UCS2", StringComparison.Ordinal) || name.Value.Contains("UTF16", StringComparison.Ordinal));

    private static bool IsIdentity(PdfName encoding) => encoding.Value.StartsWith("Identity", StringComparison.Ordinal);

    private static double Type3Scale(PdfObjectStore store, PdfDictionary font) =>
        store.Get<PdfArray>(font, "FontMatrix") is { Count: >= 1 } matrix && store.Resolve(matrix[0]) is PdfNumber scale ? scale.Value : 0.001;

    private static bool RunsDown(PdfObjectStore store, PdfObject? encoding, PdfCMap map) => encoding is PdfName { Value: var name }
        ? name.EndsWith("-V", StringComparison.Ordinal) || name == "V"
        : map.IsVertical || store.Number(encoding as PdfStream, "WMode") == 1;

    private static bool HasMetrics(PdfObjectStore store, PdfDictionary? descendant) => store.Get(descendant, "W") is not null || store.Get(descendant, "W2") is not null;

    private static (double Origin, double Down) DefaultVertical(PdfObjectStore store, PdfDictionary? descendant) => store.Get<PdfArray>(descendant, "DW2") is { Count: >= 2 } dw2
        ? (PdfNumber.ValueOf(store.Resolve(dw2[0])) / 1000, PdfNumber.ValueOf(store.Resolve(dw2[1])) / 1000)
        : (0.88, -1);

    // An embedded font without an encoding, not said to use the common letters: its codes are those of its own table.
    private static bool HasCodesOfItsOwn(PdfObjectStore store, PdfDictionary font, PdfDictionary? descriptor) =>
        store.Get(font, "Encoding") is null && ((int)store.Number(descriptor, "Flags") & (4 | 32)) != 32 && store.Get(descriptor, "FontFile2") is PdfStream;

    /// <summary>The font dictionary the decoder was made from.</summary>
    public PdfDictionary Dictionary { get; }

    public string BaseFont { get; }

    /// <summary>True for a Type 3 font, whose glyphs are drawings of any size.</summary>
    public bool IsType3 { get; }

    /// <summary>For a Type 3 font, the bounds of its glyphs in text space per unit of font size (FontBBox widened by the
    /// d1 box of each glyph procedure, through FontMatrix); null when FontBBox is absent, malformed or empty (all zeros
    /// is legal and means unknown) or a glyph procedure cannot be read. Read on first use: the procedures are decoded.</summary>
    public (double X0, double Y0, double X1, double Y1)? GlyphBounds => _glyphBounds?.Value;

    private static (double X0, double Y0, double X1, double Y1)? Type3Bounds(PdfObjectStore store, PdfDictionary font, bool isType3)
    {
        if (!isType3 || store.Get<PdfArray>(font, "FontBBox") is not { Count: 4 } box)
        {
            return null;
        }

        var v = box.Items.Select(i => store.Resolve(i) is PdfNumber n ? n.Value : 0).ToArray();
        var matrix = store.Get<PdfArray>(font, "FontMatrix") is { Count: 6 } array ? Matrix.FromArray(array) : new Matrix(0.001, 0, 0, 0.001, 0, 0);
        var bounds = TransformedBox(matrix, v[0], v[1], v[2], v[3]);
        if (bounds.X1 <= bounds.X0 || bounds.Y1 <= bounds.Y0)
        {
            return null;
        }

        // FontBBox is a promise the glyph procedures need not keep: the box each declares in d1 widens the bounds.
        try
        {
            foreach (var proc in (store.Get<PdfDictionary>(font, "CharProcs")?.Entries ?? []).Select(e => store.Resolve(e.Value)).OfType<PdfStream>())
            {
                foreach (var d1 in ContentStreamReader.Read(store.DecodeBytes(proc)).Where(o => o.Operator == "d1" && o.Operands.Count >= 6).Take(1))
                {
                    var ink = TransformedBox(matrix, Number(d1.Operands[2]), Number(d1.Operands[3]), Number(d1.Operands[4]), Number(d1.Operands[5]));
                    bounds = (Math.Min(bounds.X0, ink.X0), Math.Min(bounds.Y0, ink.Y0), Math.Max(bounds.X1, ink.X1), Math.Max(bounds.Y1, ink.Y1));
                }
            }
        }
        catch (Exception exception) when (exception is InvalidDataException or NotSupportedException)
        {
            return null;
        }

        return bounds;
    }

    private static double Number(PdfObject value) => value is PdfNumber n ? n.Value : 0;

    private static (double X0, double Y0, double X1, double Y1) TransformedBox(Matrix matrix, double x0, double y0, double x1, double y1)
    {
        var corners = new[] { matrix.Transform(x0, y0), matrix.Transform(x1, y0), matrix.Transform(x0, y1), matrix.Transform(x1, y1) };
        return (corners.Min(c => c.X), corners.Min(c => c.Y), corners.Max(c => c.X), corners.Max(c => c.Y));
    }

    public bool IsComposite { get; }

    /// <summary>True for a font written from top to bottom.</summary>
    public bool IsVertical { get; }

    /// <summary>False when the map from codes to glyphs is not in the file nor known here: where strings split, and so
    /// where each glyph is drawn, is a guess.</summary>
    public bool IsPlaced { get; } = true;

    public PdfDictionary? Descriptor { get; }

    /// <summary>Ascent and descent per unit of font size (from the descriptor, defaults 0.75 and -0.25).</summary>
    public double Ascent { get; }

    public double Descent { get; }

    /// <summary>The glyph name an encoding difference gives a code of a simple font, or null.</summary>
    public string? GlyphName(uint code) => _names.TryGetValue((int)code, out var name) ? name : null;

    /// <summary>The name of the glyph a code of a simple font draws, given by the document or by the font program, or null.</summary>
    public string? DrawnName(uint code) => GlyphName(code) ?? (_builtIn.TryGetValue((int)code, out var name) ? name : null);

    /// <summary>The character the encoding of a simple font gives a code, whatever its character map says.</summary>
    public string? Encoded(uint code) => code < 256 ? _simpleTable?[code] : null;

    /// <summary>What the font's own character map says a code stands for, null when it says nothing.</summary>
    public string? Mapped(uint code) => _toUnicode?.ToUnicode(code);

    /// <summary>How many bytes the font's own character map writes a code with, 0 when it says nothing of it.</summary>
    public int MappedLength(uint code) => _toUnicode?.TextCodeLength(code) ?? 0;

    /// <summary>The map from codes to glyphs of a composite font.</summary>
    public PdfCMap? Codes => _encoding;

    /// <summary>The character identifier of a code of a composite font (the code itself for a simple font).</summary>
    public int Cid(uint code, int length) => IsComposite && _encoding is not null ? _encoding.ToCid(code, length) : (int)code;

    /// <summary>The character identifier of a code of a composite font when the file tells it for certain; null when the
    /// map is one of the format whose content is not known here, or leaves a doubt: <see cref="Cid"/> is then a guess.</summary>
    public int? KnownCid(uint code, int length) => _isKnownMap ? _encoding?.KnownCid(code, length) : null;

    /// <summary>False when where strings split into codes is a guess.</summary>
    public bool IsSplit => !IsComposite || (_isKnownMap && _encoding is { HasCodeSpaces: true, Base: null });

    public IEnumerable<DecodedGlyph> Decode(byte[] bytes)
    {
        if (!IsComposite)
        {
            foreach (var b in bytes)
            {
                yield return new DecodedGlyph(Text(b, 1), Width(b, b), b == 32, b);
            }

            yield break;
        }

        foreach (var (code, length) in _encoding!.Codes(bytes))
        {
            var cid = _encoding.ToCid(code, length);
            var width = Width(cid, code);
            yield return new DecodedGlyph(Text(code, length), width, length == 1 && code == 32, code, length)
            {
                Vertical = !IsVertical ? null : _verticals.TryGetValue(cid, out var own) ? own : new VerticalMetrics(_defaultVertical.Down, width / 2, _defaultVertical.Origin),
            };
        }
    }

    private static readonly string[] SymbolFonts = ["Symbol", "Dingbats", "Wingdings", "Webdings"];

    // Signs that are no letters, whose glyph names are words of their own (parenleftbig, summationdisplay).
    private static readonly string[] SignNames =
    [
        ".notdef", "paren", "bracket", "brace", "angbracket", "floor", "ceiling", "bar", "integral", "contintegral", "summation", "product", "coproduct", "union", "intersection", "logical", "circle", "radical",
        "arrow", "slash", "backslash", "vextend", "hat", "tilde", "wide", "square", "bullet", "check", "star", "diamond", "heart", "club", "spade", "triangle", "box", "space", "visiblespace", "nbspace", "nonbreakingspace",
    ];

    /// <summary>True when the font does not tell what character the code stands for: its text is a guess. The font's
    /// character map answers first, then the glyph names; a map that gives no character, a private one, or the same space
    /// to several codes, says nothing. Bullets and pictograms are no letters: the private characters of symbol fonts
    /// (U+F000 to U+F0FF) count as read, like a glyph named as a sign.</summary>
    public bool IsUnread(uint code)
    {
        if (_toUnicode?.ToUnicode(code) is { } mapped)
        {
            return mapped.Length == 0 || mapped.Any(IsNoCharacter) || (code != 32 && mapped == " " && _spaces.Value > 2);
        }

        if (IsComposite)
        {
            return !_ucs2Encoding;
        }

        if (_names.TryGetValue((int)code, out var name) || _builtIn.TryGetValue((int)code, out name))
        {
            return !_isSymbol && GlyphNames.ToUnicode(name) is null && !Array.Exists(SignNames, sign => name.StartsWith(sign, StringComparison.Ordinal));
        }

        return !_isSymbol && ((_isGuessed && !IsType3) || IsAbsent(code));
    }

    // A code that the encoding of an embedded font leaves out.
    private bool IsAbsent(uint code) => _isEmbedded && code < 256 && _simpleTable?[code] is null;

    private bool IsNoCharacter(char c) => c is '\uFFFD' or (>= '\uE000' and <= '\uF8FF')
        ? !(IsSymbolic && c is >= '\uF000' and <= '\uF0FF')
        : char.IsControl(c) && c is not ('\t' or '\n' or '\r');

    private bool IsSymbolic => _isSymbol || SymbolFonts.Any(name => BaseFont.Contains(name, StringComparison.OrdinalIgnoreCase));

    // c [w1y vx vy ...] or cfirst clast w1y vx vy, for each CID (65536 at most).
    private void ReadVerticals(PdfObjectStore store, PdfArray? w2)
    {
        var items = (w2?.Items ?? []).Select(store.Resolve).ToList();
        for (var i = 0; i + 1 < items.Count;)
        {
            var first = PdfNumber.ValueOf(items[i]);
            if (items[i + 1] is PdfArray list)
            {
                var values = list.Items.Select(store.Resolve).ToList();
                for (var k = 0; (k * 3) + 2 < values.Count && k < 65536; k++)
                {
                    _verticals[(int)first + k] = Metrics(values.GetRange(k * 3, 3));
                }

                i += 2;
            }
            else
            {
                var last = Math.Min(PdfNumber.ValueOf(items[i + 1]), first + 65535);
                for (var cid = (int)first; i + 4 < items.Count && cid <= last; cid++)
                {
                    _verticals[cid] = Metrics(items.GetRange(i + 2, 3));
                }

                i += 5;
            }
        }

        static VerticalMetrics Metrics(List<PdfObject?> v) => new(PdfNumber.ValueOf(v[0]) / 1000, PdfNumber.ValueOf(v[1]) / 1000, PdfNumber.ValueOf(v[2]) / 1000);
    }

    private string Text(uint code, int length)
    {
        if (_toUnicode?.ToUnicode(code) is { } mapped)
        {
            return mapped;
        }

        if (_ucs2Encoding)
        {
            return ((char)code).ToString();
        }

        if (_simpleTable is not null && code < 256 && _simpleTable[code] is { } text)
        {
            return text;
        }

        // Unknown: U+FFFD for a composite font, the byte itself (Latin-1) for a simple one.
        return IsComposite || length > 1 ? "�" : ((char)code).ToString();
    }

    private double Width(int index, uint code)
    {
        if (_widths.TryGetValue(index, out var width))
        {
            return width * _scale;
        }

        if (_standardMetrics is not null)
        {
            var text = Text(code, 1);
            var codePoint = text.Length > 0 ? char.ConvertToUtf32(text, 0) : ' ';
            var glyph = _standardMetrics.GetGlyphIndex(codePoint);
            return _standardMetrics.GetAdvanceWidth(glyph) / (double)_standardMetrics.UnitsPerEm;
        }

        return _defaultWidth * _scale;
    }

    private void ReadSimpleWidths(PdfObjectStore store, PdfDictionary font)
    {
        var first = (int)store.Number(font, "FirstChar");
        if (store.Get<PdfArray>(font, "Widths") is not { } widths)
        {
            return;
        }

        for (var i = 0; i < widths.Count; i++)
        {
            if (store.Resolve(widths[i]) is PdfNumber n)
            {
                _widths[first + i] = n.Value;
            }
        }
    }

    // c [w1 w2 ...]: consecutive CIDs from c (65536 at most).
    private void ReadWidthList(PdfObjectStore store, int first, PdfArray list)
    {
        for (var k = 0; k < list.Count && k < 65536; k++)
        {
            if (store.Resolve(list[k]) is PdfNumber n)
            {
                _widths[first + k] = n.Value;
            }
        }
    }

    // cfirst clast w: one width for a range of CIDs (65536 at most).
    private void ReadWidthRange(int first, int last, double width)
    {
        for (var cid = first; cid <= last && cid - first < 65536; cid++)
        {
            _widths[cid] = width;
        }
    }

    private void ReadCidWidths(PdfObjectStore store, PdfArray? w)
    {
        if (w is null)
        {
            return;
        }

        var items = w.Items.Select(store.Resolve).ToList();
        for (var i = 0; i + 1 < items.Count;)
        {
            if (items[i] is not PdfNumber first)
            {
                i++;
                continue;
            }

            if (items[i + 1] is PdfArray list)
            {
                ReadWidthList(store, first.IntValue, list);
                i += 2;
            }
            else if (i + 2 < items.Count && items[i + 1] is PdfNumber last && items[i + 2] is PdfNumber value)
            {
                ReadWidthRange(first.IntValue, last.IntValue, value.Value);
                i += 3;
            }
            else
            {
                i++;
            }
        }
    }

    private static string?[] SimpleEncoding(PdfObjectStore store, PdfDictionary font, string subtype, Dictionary<int, string> builtIn, Dictionary<int, string> names)
    {
        var encoding = store.Get(font, "Encoding");
        var table = BaseTable(store, font, subtype, encoding);
        foreach (var (code, name) in builtIn)
        {
            table[code] = GlyphNames.ToUnicode(name) ?? table[code];
        }

        if (encoding is PdfDictionary withDifferences && store.Get<PdfArray>(withDifferences, "Differences") is { } differences)
        {
            ApplyDifferences(store, differences, table, names);
        }

        return table;
    }

    // The named base encoding (or the font's default), the Symbol table for a symbol font without one.
    private static string?[] BaseTable(PdfObjectStore store, PdfDictionary font, string subtype, PdfObject? encoding)
    {
        var baseFont = store.Get(font, "BaseFont") is PdfName b ? b.Value : string.Empty;
        if (baseFont.Contains("Symbol", StringComparison.Ordinal) && encoding is not PdfName)
        {
            return (string?[])StandardEncodings.Symbol.Clone();
        }

        var baseName = encoding switch
        {
            PdfName name => name.Value,
            PdfDictionary dictionary when store.Get(dictionary, "BaseEncoding") is PdfName name => name.Value,
            _ => subtype == "TrueType" ? "WinAnsiEncoding" : "StandardEncoding",
        };
        return (string?[])StandardEncodings.Named(baseName).Clone();
    }

    // Differences: a code, then the glyph names of that code and the following ones.
    private static void ApplyDifferences(PdfObjectStore store, PdfArray differences, string?[] table, Dictionary<int, string> names)
    {
        var code = 0;
        foreach (var item in differences.Items.Select(store.Resolve))
        {
            if (item is PdfNumber n)
            {
                code = n.IntValue;
            }
            else if (item is PdfName glyph && code is >= 0 and < 256)
            {
                names[code] = glyph.Value;
                table[code] = GlyphNames.ToUnicode(glyph.Value) ?? table[code];
                code++;
            }
        }
    }

    private static TrueTypeFont? StandardFace(string baseFont)
    {
        var name = baseFont.Contains('+') ? baseFont[(baseFont.IndexOf('+') + 1)..] : baseFont;
        var bold = name.Contains("Bold", StringComparison.OrdinalIgnoreCase);
        var italic = name.Contains("Italic", StringComparison.OrdinalIgnoreCase) || name.Contains("Oblique", StringComparison.OrdinalIgnoreCase);
        var stem = name.StartsWith("Courier", StringComparison.OrdinalIgnoreCase) ? "LiberationMono"
            : name.StartsWith("Times", StringComparison.OrdinalIgnoreCase) ? "LiberationSerif"
            : name.StartsWith("Helvetica", StringComparison.OrdinalIgnoreCase) || name.StartsWith("Arial", StringComparison.OrdinalIgnoreCase) ? "LiberationSans"
            : null;
        return stem is null ? null : FontLibrary.Bundled(stem, bold, italic);
    }

    private static T? Safe<T>(Func<T> parse)
        where T : class
    {
        try
        {
            return parse();
        }
        catch (Exception exception) when (exception is InvalidDataException or NotSupportedException or FormatException)
        {
            return null;
        }
    }
}
