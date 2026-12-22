// SPDX-License-Identifier: EUPL-1.2
using System.Globalization;
using System.Text;
using LyraEuropa.Documents.Pdf.Objects;
using LyraEuropa.Documents.Pdf.Text;

namespace LyraEuropa.Documents.Pdf.Editing;

/// <summary>
/// Rebuilds the fonts the pages use, for the codes they show and no other: widths, encodings and character maps say
/// nothing of the letters that left, and most font programs lose the shapes of those letters,
/// unless which glyphs the codes draw is a guess (<see cref="DrawnGlyphs"/>). What describes a font leaves; the name of an embedded font stays only when it is the name of a common family.
/// </summary>
internal sealed class DisplayedFonts(DisplayedObjects objects)
{
    // A character map gives a code a letter, or the few letters of a ligature.
    private const int LongestLetter = 4;

    private static readonly string[] Families =
    [
        "Arial", "Helvetica", "Times", "Courier", "Calibri", "Cambria", "Candara", "Consolas", "Constantia", "Corbel", "Verdana", "Georgia", "Tahoma", "Trebuchet", "Garamond", "Palatino", "BookAntiqua",
        "Century", "Bookman", "Segoe", "Aptos", "Liberation", "DejaVu", "Noto", "OpenSans", "Roboto", "Lato", "Montserrat", "SourceSans", "SourceSerif", "Carlito", "Caladea", "Symbol", "ZapfDingbats", "Wingdings", "Webdings",
        "Impact", "ComicSans", "MSGothic", "MSMincho", "SimSun", "SimHei", "Malgun", "Batang", "Meiryo", "MinionPro", "MyriadPro", "Univers", "Frutiger", "Futura", "GillSans", "Optima", "Rockwell",
    ];

    private static readonly string[] Styles = ["Regular", "Bold", "Italic", "Oblique", "Roman", "Light", "Medium", "SemiBold", "Black", "Narrow", "Condensed", "New", "Neue", "UI", "Sans", "Serif", "Mono", "MT", "PS", "Std", "Pro", "MS", "W", "Schoolbook", "Linotype", "Nova", "Book", "CJK", "Text", "Display", "Symbols", "Math", "3", "2"];

    private readonly Dictionary<PdfDictionary, Used> _fonts = new(ReferenceEqualityComparer.Instance);

    /// <summary>A font, the codes shown with it and the objects it is written in.</summary>
    private sealed class Used(PdfDictionary source, PdfFontDecoder decoder, int number, int page)
    {
        public PdfDictionary Source { get; } = source;

        public PdfFontDecoder Decoder { get; } = decoder;

        public int Number { get; } = number;

        public int Page { get; } = page;

        /// <summary>The codes shown, with how many bytes each takes.</summary>
        public SortedSet<(uint Code, int Length)> Codes { get; } = [];

        /// <summary>The codes the font's own map gives a letter, found in the strings when where they split is a guess.</summary>
        public SortedSet<(uint Code, int Length)> Spelled { get; } = [];

        public bool Shows(uint code) => Codes.Contains((code, 1));

        /// <summary>The codes shown whose letter the font does not tell.</summary>
        public HashSet<uint> Unread { get; } = [];

        public Dictionary<string, PdfReference> Parts { get; } = new(StringComparer.Ordinal);

        public bool IsDue { get; set; } = true;
    }

    /// <summary>The font to name in resources; it is written once its codes are known.</summary>
    public PdfReference Use(PdfDictionary font) => Part(Of(font), string.Empty, null);

    /// <summary>Notes the codes shown with a font, and adds what they say to <paramref name="shown"/>.</summary>
    public void Shows(PdfDictionary? font, IEnumerable<PdfString> texts, StringBuilder shown)
    {
        if (font is null)
        {
            return;
        }

        var (used, strings) = (Of(font), texts.Select(t => t.Bytes).ToList());
        if (!used.Decoder.IsSplit)
        {
            Spell(used, strings);
        }

        foreach (var glyph in strings.SelectMany(used.Decoder.Decode))
        {
            if (used.Codes.Add((glyph.Code, glyph.Length)))
            {
                used.IsDue = true;
                if (used.Decoder.IsUnread(glyph.Code))
                {
                    used.Unread.Add(glyph.Code);
                }
            }

            if (used.Unread.Count > 0 && used.Unread.Contains(glyph.Code))
            {
                objects.Losses.Add(RedactGapCodes.RedactTextUnreadable, objects.Page);
            }

            shown.Append(glyph.Text);
        }
    }

    // Every group of bytes the map of letters has a code for.
    private static void Spell(Used font, List<byte[]> strings)
    {
        foreach (var bytes in strings)
        {
            for (var start = 0; start < bytes.Length; start++)
            {
                var code = 0u;
                for (var length = 1; length <= 4 && start + length <= bytes.Length; length++)
                {
                    code = (code << 8) | bytes[start + length - 1];
                    if (font.Decoder.MappedLength(code) == length && font.Spelled.Add((code, length)))
                    {
                        font.IsDue = true;
                    }
                }
            }
        }
    }

    /// <summary>Writes a font whose codes changed since it was; false when there is none. The fonts whose letters are
    /// drawings come first: they may show letters of others.</summary>
    public bool WriteNext()
    {
        if (_fonts.Values.Where(f => f.IsDue).OrderByDescending(f => f.Decoder.IsType3).FirstOrDefault() is not { } font)
        {
            return false;
        }

        font.IsDue = false;
        objects.Page = font.Page;
        Part(font, string.Empty, font.Decoder.IsType3 ? Drawn(font) : font.Decoder.IsComposite ? Composite(font) : Simple(font));
        return true;
    }

    private Used Of(PdfDictionary font)
    {
        if (!_fonts.TryGetValue(font, out var used))
        {
            _fonts[font] = used = new Used(font, objects.Context.Font(font), _fonts.Count + 1, objects.Page);
        }

        return used;
    }

    // An object of a font keeps its number when the font is written again with more codes.
    private PdfReference Part(Used font, string part, PdfObject? value)
    {
        if (!font.Parts.TryGetValue(part, out var reference))
        {
            font.Parts[part] = reference = objects.Table.Reserve();
        }

        if (value is not null)
        {
            objects.Table.Set(reference, value);
        }

        return reference;
    }

    private PdfDictionary Simple(Used font)
    {
        var kind = objects.Get(font.Source, "Subtype") is PdfName { Value: "TrueType" or "MMType1" } name ? name : PdfName.Of("Type1");
        var copy = new PdfDictionary().SetName("Type", "Font").Set("Subtype", kind).SetName("BaseFont", Name(font, font.Source)).Set("Encoding", Encoding(font, false)).Set("ToUnicode", ToUnicode(font));
        Widths(font, copy);
        return copy.Set("FontDescriptor", Descriptor(font, font.Source));
    }

    private void Widths(Used font, PdfDictionary copy)
    {
        if (objects.Get<PdfArray>(font.Source, "Widths") is not { } widths)
        {
            return;
        }

        var start = (int)PdfNumber.ValueOf(objects.Get(font.Source, "FirstChar"));
        var codes = font.Codes.Select(c => (int)c.Code).Where(c => c >= start && c - start < widths.Count).ToList();
        var (first, last) = codes.Count == 0 ? (start, start) : (codes[0], codes[^1]);
        copy.SetNumber("FirstChar", first).SetNumber("LastChar", last);
        var missing = objects.Get(objects.Get<PdfDictionary>(font.Source, "FontDescriptor"), "MissingWidth") as PdfNumber ?? PdfNumber.Of(0);
        copy.Set("Widths", new PdfArray(Enumerable.Range(first, last - first + 1).Select(c => !font.Shows((uint)c) || c - start >= widths.Count ? PdfNumber.Of(0) : objects.Resolve(widths[c - start]) as PdfNumber ?? missing)));
    }

    // The names of the letters shown; a font whose letters are drawings names them as it likes, so they are numbered.
    private PdfObject? Encoding(Used font, bool isDrawn)
    {
        var encoding = objects.Get(font.Source, "Encoding");
        if (encoding is not PdfDictionary dictionary)
        {
            return DisplayedObjects.Known(encoding, DisplayedNames.Encodings);
        }

        var differences = new List<PdfObject>();
        long next = -1;
        foreach (var code in font.Codes.Select(c => c.Code).Where(c => font.Decoder.GlyphName(c) is not null))
        {
            var name = font.Decoder.GlyphName(code)!;
            if (code != next)
            {
                differences.Add(PdfNumber.Of(code));
            }

            if (!isDrawn && !IsLetterName(name))
            {
                objects.Context.Check(name, font.Page);
            }

            differences.Add(PdfName.Of(isDrawn ? DrawnName(name, code) : name));
            next = code + 1L;
        }

        return new PdfDictionary().SetName("Type", "Encoding").Set("BaseEncoding", DisplayedObjects.Known(objects.Get(dictionary, "BaseEncoding"), DisplayedNames.Encodings))
            .Set("Differences", differences.Count == 0 ? null : new PdfArray(differences));
    }

    private static bool IsLetterName(string name) => !name.Contains('.', StringComparison.Ordinal) && GlyphNames.ToUnicode(name) is not null;

    private static string DrawnName(string name, uint code) => IsLetterName(name) ? name : "g" + code.ToString(CultureInfo.InvariantCulture);

    private PdfDictionary Drawn(Used font)
    {
        var resources = objects.Get<PdfDictionary>(font.Source, "Resources");
        var (procedures, written) = (objects.Get<PdfDictionary>(font.Source, "CharProcs"), new PdfDictionary());
        foreach (var (code, _) in font.Codes)
        {
            if (font.Decoder.GlyphName(code) is { } name && objects.Get(procedures, name) is PdfStream procedure)
            {
                written.Set(DrawnName(name, code), objects.Once(procedure, resources, () => objects.Content(procedure, objects.Get<PdfDictionary>(procedure, "Resources") ?? resources)));
            }
        }

        var copy = new PdfDictionary().SetName("Type", "Font").SetName("Subtype", "Type3").Set("CharProcs", written).Set("Encoding", Encoding(font, true)).Set("ToUnicode", ToUnicode(font));
        Widths(font, copy);
        return objects.Copied(copy, font.Source, "FontBBox", "FontMatrix").Set("Resources", new PdfDictionary());
    }

    private PdfDictionary Composite(Used font)
    {
        var descendant = objects.Get<PdfArray>(font.Source, "DescendantFonts") is { Count: > 0 } several ? objects.Resolve(several[0]) as PdfDictionary : null;
        var kind = objects.Get(descendant, "Subtype") is PdfName { Value: "CIDFontType0" } type ? type : PdfName.Of("CIDFontType2");
        var name = Name(font, descendant ?? font.Source);
        var written = new PdfDictionary().SetName("Type", "Font").Set("Subtype", kind).SetName("BaseFont", name).Set("CIDSystemInfo", Collection(objects.Get<PdfDictionary>(descendant, "CIDSystemInfo")));
        if (descendant is not null)
        {
            // Without the identifiers of the letters shown, all that is said of the others stays.
            var cids = Use(font, descendant).Cids();
            objects.Copied(written, descendant, "DW", "DW2").Set("W", Metrics(descendant, "W", 1, cids)).Set("W2", Metrics(descendant, "W2", 3, cids));
            written.Set("CIDToGIDMap", objects.Get(descendant, "CIDToGIDMap") switch
            {
                PdfStream map => Part(font, "CIDToGIDMap", objects.Data.Changed(map, data => Glyphs(data, cids))),
                PdfName => PdfName.Of("Identity"),
                _ => null,
            });
            written.Set("FontDescriptor", Descriptor(font, descendant));
        }

        return new PdfDictionary().SetName("Type", "Font").SetName("Subtype", "Type0").SetName("BaseFont", name).Set("Encoding", Codes(font)).Set("ToUnicode", ToUnicode(font))
            .Set("DescendantFonts", new PdfArray(Part(font, "DescendantFonts", written)));
    }

    // The glyph of each identifier shown, no other.
    private static byte[] Glyphs(byte[] map, List<int>? cids)
    {
        if (cids is null)
        {
            return map[..Math.Min(map.Length, 2 * 0x10000)];
        }

        var clean = new byte[Math.Min(map.Length, cids.Count == 0 ? 0 : (2 * cids[^1]) + 2)];
        foreach (var cid in cids.Where(c => c >= 0 && (2 * c) + 1 < clean.Length))
        {
            map.AsSpan(2 * cid, 2).CopyTo(clean.AsSpan(2 * cid));
        }

        return clean;
    }

    private PdfDictionary Collection(PdfDictionary? source)
    {
        PdfString Known(string key, string other) => objects.Get(source, key) is PdfString text && DisplayedNames.Collections.Contains(text.ToText()) ? PdfString.FromText(text.ToText()) : PdfString.FromText(other);
        return new PdfDictionary().Set("Registry", Known("Registry", "Adobe")).Set("Ordering", Known("Ordering", "Identity")).Set("Supplement", objects.Get(source, "Supplement") as PdfNumber ?? PdfNumber.Of(0));
    }

    // "c [w ...]" and "first last w" become one list for each identifier shown.
    private PdfObject? Metrics(PdfDictionary descendant, string key, int size, List<int>? cids)
    {
        if (objects.Get<PdfArray>(descendant, key) is not { } source || cids is null)
        {
            return objects.Numbers(descendant, key) as PdfArray;
        }

        var (items, shown, found) = (source.Items.Select(objects.Resolve).ToList(), cids.ToHashSet(), new SortedDictionary<int, PdfObject>());
        for (var i = 0; i + 1 < items.Count;)
        {
            var first = (int)PdfNumber.ValueOf(items[i]);
            if (items[i + 1] is PdfArray list)
            {
                var values = list.Items.Select(objects.Resolve).ToList();
                for (var k = 0; ((k + 1) * size) - 1 < values.Count; k++)
                {
                    Add(first + k, values.GetRange(k * size, size));
                }

                i += 2;
                continue;
            }

            var last = PdfNumber.ValueOf(items[i + 1]);
            if (i + 1 + size < items.Count)
            {
                foreach (var cid in cids.Where(c => c >= first && c <= last))
                {
                    Add(cid, items.GetRange(i + 2, size));
                }
            }

            i += 2 + size;
        }

        return new PdfArray(found.SelectMany(f => new[] { PdfNumber.Of(f.Key), f.Value }));

        // What is no number gives no width, and counts for zero in a vertical metric.
        void Add(int cid, List<PdfObject?> values)
        {
            if (shown.Contains(cid) && (size > 1 || values[0] is PdfNumber))
            {
                found[cid] = new PdfArray(values.Select(v => v as PdfNumber ?? PdfNumber.Of(0)));
            }
        }
    }

    // How strings split into codes and which glyph each one draws: a map everyone knows, or that of the codes shown.
    private PdfObject? Codes(Used font)
    {
        var encoding = objects.Get(font.Source, "Encoding");
        if (encoding is not PdfStream || font.Decoder.Codes is not { } map)
        {
            return encoding is PdfName name && IsKnownMap(name.Value) ? name : PdfName.Of(font.Decoder.IsVertical ? "Identity-V" : "Identity-H");
        }

        var text = new StringBuilder(Prologue("Codes", 1));
        var parent = map.Base is { } known && IsKnownMap(known) ? known : null;
        text.Append(parent is null ? string.Empty : $"/{parent} usecmap\n");
        text.Append(CultureInfo.InvariantCulture, $"/WMode {(font.Decoder.IsVertical ? 1 : 0)} def\n");
        Spaces(text, map.CodeSpaces);
        if (font.Decoder.IsSplit)
        {
            Lines(text, "cidchar", font.Codes.Select(c => (c.Code, c.Length, Cid: map.MappedCid(c.Code, c.Length))).Where(c => c.Cid is not null).Select(c => $"<{Hex(c.Code, c.Length)}> {c.Cid!.Value.ToString(CultureInfo.InvariantCulture)}"));
        }
        else
        {
            // The codes shown are a guess: the map stays whole.
            Lines(text, "cidrange", map.Ranges.Select(Range));
            Lines(text, "notdefrange", map.UndefinedRanges.Select(Range));
        }

        var written = RedactionContext.Compressed(System.Text.Encoding.ASCII.GetBytes(text.Append(Epilogue).ToString()));
        written.SetName("Type", "CMap").SetName("CMapName", "Codes").Set("CIDSystemInfo", Collection(null)).SetNumber("WMode", font.Decoder.IsVertical ? 1 : 0).Set("UseCMap", parent is null ? null : PdfName.Of(parent));
        return Part(font, "Encoding", written);
    }

    private static string Range(CidRange range) => $"<{Hex(range.Low, range.Length)}> <{Hex(range.High, range.Length)}> {range.Cid.ToString(CultureInfo.InvariantCulture)}";

    // The maps of the format: Identity-H, UniGB-UCS2-H, 90ms-RKSJ-V...
    private static bool IsKnownMap(string name)
    {
        var parts = name.Split('-');
        return parts[^1] is "H" or "V" && parts.SkipLast(1).All(p => MapNames.Contains(p));
    }

    private static readonly HashSet<string> MapNames = new(StringComparer.Ordinal)
    {
        "Identity", "GB", "GBpc", "GBK", "GBKp", "GBK2K", "UniGB", "UniCNS", "UniJIS", "UniJIS2004", "UniKS", "UCS2", "UTF16", "UTF8", "UTF32", "HW", "EUC", "B5pc", "HKscs", "B5", "ETen", "ETenms", "CNS", "83pv", "90ms", "90msp", "90pv",
        "RKSJ", "Add", "Ext", "KSC", "KSCms", "KSCpc", "UHC", "Johab",
    };

    private PdfReference? ToUnicode(Used font)
    {
        var letters = font.Codes.Union(font.Spelled).Select(c => (c.Code, c.Length, Text: font.Decoder.Mapped(c.Code))).Where(l => l.Text is not null).ToList();
        if (letters.Count == 0)
        {
            return null;
        }

        var text = new StringBuilder(Prologue("Letters", 2));
        Spaces(text, letters.Select(l => l.Length).Distinct().Select(length => (length, 0u, length == 4 ? uint.MaxValue : (1u << (8 * length)) - 1)));
        Lines(text, "bfchar", letters.Select(l => $"<{Hex(l.Code, l.Length)}> <{Convert.ToHexString(System.Text.Encoding.BigEndianUnicode.GetBytes(l.Text!.Length <= LongestLetter ? l.Text : "\uFFFD"))}>"));
        return Part(font, "ToUnicode", RedactionContext.Compressed(System.Text.Encoding.ASCII.GetBytes(text.Append(Epilogue).ToString())));
    }

    private const string Epilogue = "endcmap\nCMapName currentdict /CMap defineresource pop\nend\nend\n";

    private static string Prologue(string name, int kind) =>
        $"/CIDInit /ProcSet findresource begin\n12 dict begin\nbegincmap\n/CIDSystemInfo << /Registry (Adobe) /Ordering ({(kind == 2 ? "UCS" : "Identity")}) /Supplement 0 >> def\n/CMapName /{name} def\n/CMapType {(kind == 2 ? "2" : "1")} def\n";

    private static string Hex(uint code, int length) => code.ToString("X" + (2 * length).ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);

    private static void Spaces(StringBuilder text, IEnumerable<(int Length, uint Low, uint High)> spaces) =>
        Lines(text, "codespacerange", spaces.Select(s => $"<{Hex(s.Low, s.Length)}> <{Hex(s.High, s.Length)}>"));

    // The entries of a map, in sections of 100 at most.
    private static void Lines(StringBuilder text, string section, IEnumerable<string> lines)
    {
        foreach (var part in lines.Chunk(100))
        {
            text.Append(CultureInfo.InvariantCulture, $"{part.Length} begin{section}\n{string.Join('\n', part)}\nend{section}\n");
        }
    }

    private PdfReference? Descriptor(Used font, PdfDictionary owner)
    {
        if (objects.Get<PdfDictionary>(owner, "FontDescriptor") is not { } descriptor)
        {
            return null;
        }

        var copy = objects.Copied(new PdfDictionary().SetName("Type", "FontDescriptor").SetName("FontName", Name(font, owner)), descriptor, "Flags", "FontBBox", "ItalicAngle", "Ascent", "Descent", "Leading",
            "CapHeight", "XHeight", "StemV", "StemH", "AvgWidth", "MaxWidth", "MissingWidth", "FontWeight");
        if (objects.Get(descriptor, "FontFile") is PdfStream type1)
        {
            copy.Set("FontFile", objects.Once(type1, null, () => objects.Copied(objects.Data.Changed(type1, DisplayedPrograms.Type1), type1, "Length1", "Length2", "Length3")));
        }

        if (objects.Get(descriptor, "FontFile2") is PdfStream trueType)
        {
            copy.Set("FontFile2", objects.Once(trueType, null, () => Sized(objects.Data.Changed(trueType, data => DisplayedPrograms.Font(data, DrawnGlyphs.TrueType(Uses(trueType)), DisplayedPrograms.Compact)))));
        }

        if (objects.Get(descriptor, "FontFile3") is PdfStream compact)
        {
            var kind = objects.Get(compact, "Subtype") is PdfName { Value: "Type1C" or "CIDFontType0C" or "OpenType" } known ? known : null;
            copy.Set("FontFile3", objects.Once(compact, null, () => objects.Data.Changed(compact, data => data is [(byte)'O', (byte)'T', ..] or [0, 1, 0, 0, ..] ? DisplayedPrograms.Font(data, DrawnGlyphs.TrueType(Uses(compact)), font => Compact(font, compact)) : Compact(data, compact)).Set("Subtype", kind)));
        }

        return Part(font, "FontDescriptor", copy);
    }

    // Several fonts of the document may share one program: all their codes count.
    private List<ProgramUse> Uses(PdfStream program) => _fonts.Values.Select(font => (Font: font, Owner: Owner(font))).Where(f => objects.Get<PdfDictionary>(f.Owner, "FontDescriptor") is { } descriptor
        && (ReferenceEquals(objects.Get(descriptor, "FontFile2"), program) || ReferenceEquals(objects.Get(descriptor, "FontFile3"), program))).Select(f => Use(f.Font, f.Owner)).ToList();

    private PdfDictionary Owner(Used font) => font.Decoder.IsComposite && objects.Get<PdfArray>(font.Source, "DescendantFonts") is { Count: > 0 } several && objects.Resolve(several[0]) is PdfDictionary descendant ? descendant : font.Source;

    private ProgramUse Use(Used font, PdfDictionary owner)
    {
        var encoding = objects.Get(font.Source, "Encoding");
        var (isExpert, isWhole) = (((encoding is PdfDictionary dictionary ? objects.Get(dictionary, "BaseEncoding") : encoding) as PdfName)?.Value == "MacExpertEncoding", true);
        var map = objects.Get(owner, "CIDToGIDMap");
        var glyphs = map is PdfStream stream ? objects.Context.Store.ReadBytes(stream, out isWhole) : null;
        return new ProgramUse(font.Decoder, font.Codes, (objects.Get(owner, "Subtype") as PdfName)?.Value, isExpert, map is not null, glyphs, isWhole);
    }

    private byte[]? Compact(byte[] font, PdfStream program) => DisplayedPrograms.Compact(font) is { } clean ? DrawnGlyphs.Compact(clean, Uses(program)) : null;

    private PdfStream Sized(PdfStream font)
    {
        font.SetNumber("Length1", objects.Context.Store.ReadBytes(font, out _)?.Length ?? 0);
        return font;
    }

    // A viewer looks for the font by its name only when the file does not hold it.
    private string Name(Used font, PdfDictionary owner)
    {
        var name = (objects.Get(owner, "BaseFont") as PdfName ?? objects.Get(font.Source, "BaseFont") as PdfName)?.Value ?? "Font";
        var (tag, family) = name.Length > 7 && name[6] == '+' && name[..6].All(char.IsAsciiLetterUpper) ? (name[..7], name[7..]) : (string.Empty, name);
        if (IsCommon(family))
        {
            return family == name ? family : Tag(font) + family;
        }

        var descriptor = objects.Get<PdfDictionary>(owner, "FontDescriptor");
        if (objects.Get(descriptor, "FontFile") is PdfStream || objects.Get(descriptor, "FontFile2") is PdfStream || objects.Get(descriptor, "FontFile3") is PdfStream)
        {
            objects.Losses.Add(RedactGapCodes.RedactResourceNamesRemoved);
            return Tag(font) + "Font" + font.Number.ToString(CultureInfo.InvariantCulture);
        }

        objects.Context.Check(family, font.Page);
        return tag.Length == 0 ? family : Tag(font) + family;
    }

    // Six capitals before the name of a font that holds part of its letters.
    private static string Tag(Used font) => string.Create(7, font.Number, (tag, number) =>
    {
        for (var i = 5; i >= 0; i--)
        {
            tag[i] = (char)('A' + (number % 26));
            number /= 26;
        }

        tag[6] = '+';
    });

    private static bool IsCommon(string name)
    {
        var rest = new string([.. name.Where(c => c is not ('-' or ',' or ' ' or '_'))]);
        if (Families.FirstOrDefault(f => rest.StartsWith(f, StringComparison.OrdinalIgnoreCase)) is not { } family)
        {
            return false;
        }

        rest = rest[family.Length..];
        while (rest.Length > 0 && Styles.FirstOrDefault(s => rest.StartsWith(s, StringComparison.OrdinalIgnoreCase)) is { } style)
        {
            rest = rest[style.Length..];
        }

        return rest.Length == 0;
    }
}
