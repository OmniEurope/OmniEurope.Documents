// SPDX-License-Identifier: EUPL-1.2
using System.Globalization;
using LyraEuropa.Documents.Fonts;
using LyraEuropa.Documents.Imaging;
using LyraEuropa.Documents.Pdf;
using LyraEuropa.Documents.Pdf.Editing;
using LyraEuropa.Documents.Pdf.Objects;
using LyraEuropa.Documents.Pdf.Reading;
using LyraEuropa.Documents.Pdf.Rendering;
using LyraEuropa.Documents.Pdf.Rendering.Fonts;
using LyraEuropa.Documents.Pdf.Text;
using static LyraEuropa.Documents.Tests.Pdf.RedactionPdf;

namespace LyraEuropa.Documents.Tests.Pdf;

/// <summary>A redaction empties the letters no page uses any more in embedded fonts. Every letter a page still draws keeps its
/// shape and its width; when the document does not tell which glyph a code draws, the font keeps them all.</summary>
public sealed class PdfRedactionLetterShapeTests
{
    internal const int GlyphCount = 40;
    private const string TwoByteSpace = "1 begincodespacerange <0000> <FFFF> endcodespacerange ";
    internal const string Fonts = "<< /Font << /F1 7 0 R /F3 8 0 R /F4 9 0 R >> >>";
    internal const string NoFont = "<< /Unused true >>";
    private const string FirstObject = "12 0 R";

    // The maps of the format whose content the package does not have.
    private static readonly string[] Predefined =
    [
        "UniJIS-UTF16-H", "UniJIS-UTF16-V", "90ms-RKSJ-H", "90ms-RKSJ-V", "UniGB-UCS2-H", "GBK-EUC-H", "UniCNS-UTF16-V", "ETen-B5-H", "UniKS-UCS2-H", "KSCms-UHC-H", "KSCms-UHC-HW-V", "EUC-H", "H", "V",
    ];

    /// <summary>What a document shows with its font: codes a page keeps, codes that leave.</summary>
    internal static byte[] Document(string font, string descendantOrDescriptor, byte[] program, string programEntries, string shown, string removed, string second = NoFont, params object[] extra) =>
        TwoPages($"BT /F1 5 Tf 60 20 Td (TOPSECRET) Tj ET BT /F3 5 Tf 10 40 Td <{removed}> Tj ET", $"BT /F3 20 Tf 60 150 Td <{shown}> Tj ET", Fonts, [font, second, descendantOrDescriptor, RawPdf.Stream(programEntries, program), .. extra]);

    internal static string Type0(string encoding, string more = "") => $"<< /Type /Font /Subtype /Type0 /BaseFont /Test /Encoding {encoding} /DescendantFonts [10 0 R] {more} >>";

    internal static string Descendant(string kind, string file, string entries) =>
        $"<< /Type /Font /Subtype /{kind} /BaseFont /Test /CIDSystemInfo << /Registry (Adobe) /Ordering (Japan1) /Supplement 0 >> /FontDescriptor << /Type /FontDescriptor /FontName /Test /Flags 4 /{file} 11 0 R >> {entries} >>";

    internal static PdfRedactionResult Redacted(byte[] source) => PdfRedactor.Redact(PdfDocument.Open(source), [new PdfRedaction(1, Area)]);

    internal static byte[] Pixels(byte[] pdf) =>
        PdfRenderer.Render(PdfDocument.Open(pdf).GetPage(2), new PdfRenderOptions { Dpi = 72 }, TestContext.Current.CancellationToken).Image.ConvertTo(ImageColorType.Rgba).Pixels;

    internal static List<PdfDictionary> EmbeddedFonts(PdfObjectStore store) => store.ObjectNumbers.Order().Select(n => store.Resolve(new PdfReference(n, 0))).OfType<PdfDictionary>()
        .Where(d => store.Get(d, "Subtype") is PdfName { Value: "Type0" } || (store.Get(d, "Subtype") is PdfName { Value: "Type1" or "TrueType" } && store.Get(d, "FontDescriptor") is not null)).ToList();

    internal static PdfDictionary Owner(PdfObjectStore store, PdfDictionary font) => store.Get<PdfArray>(font, "DescendantFonts") is { } several ? (PdfDictionary)store.Resolve(several[0])! : font;

    /// <summary>The outline of every glyph of the program, by its number and nothing else.</summary>
    private static List<string> Outlines(PdfObjectStore store, PdfDictionary font)
    {
        var descriptor = store.Get<PdfDictionary>(Owner(store, font), "FontDescriptor");
        if (store.Get(descriptor, "FontFile2") is PdfStream trueType)
        {
            var glyphs = TrueTypeFont.Load(store.DecodeBytes(trueType)).Glyphs!;
            return [.. Enumerable.Range(0, GlyphCount).Select(g => Text(GlyphShape.FromQuadratic(glyphs.GetOutline(g), 1)))];
        }

        var data = store.DecodeBytes((PdfStream)store.Get(descriptor, "FontFile3")!);
        var compact = new CffFont(data.AsSpan().StartsWith("OTTO"u8) ? data[28..] : data);
        return [.. Enumerable.Range(0, compact.GlyphCount).Select(g => Text(compact.Outline(g)))];
    }

    private static string Text(GlyphShape? shape) => string.Join(' ', (shape?.Commands ?? []).Where(c => c.Op != 'Z').Select(c => $"{c.Op}{Math.Round(c.X1, 4)},{Math.Round(c.Y1, 4)}"));

    /// <summary>The width and the vertical metrics of an identifier, read without the character map of the font.</summary>
    private static (double, VerticalMetrics?) Metrics(PdfObjectStore store, PdfDictionary font, int cid)
    {
        var plain = new PdfDictionary().SetName("Type", "Font").SetName("Subtype", "Type0").SetName("Encoding", "Identity-V").Set("DescendantFonts", new PdfArray(Owner(store, font)));
        var glyph = new PdfFontDecoder(store, plain).Decode([(byte)(cid >> 8), (byte)cid]).Single();
        return (glyph.Advance, glyph.Vertical);
    }

    private static List<string> Drawn(PdfObjectStore store, PdfDictionary font, string shown)
    {
        var drawn = RenderFonts.Load(store, font, FontLibrary.Default, gap => Assert.Fail(gap.ToString()));
        return [.. drawn.Decoder.Decode(Convert.FromHexString(shown)).Select(g => $"{g.Code:X}/{g.Length} {g.Advance} {g.Vertical} {Text(drawn.Shape(g))}")];
    }

    /// <summary>Redacts, and compares what the font draws. <paramref name="glyphs"/> and <paramref name="cids"/> are those the page
    /// shows, null when nobody can tell from the file; <paramref name="gone"/> are glyphs that only the removed text used.</summary>
    internal static PdfRedactionResult AssertKept(byte[] source, string shown, IReadOnlyCollection<int>? glyphs, IReadOnlyCollection<int>? cids, IReadOnlyCollection<int> gone)
    {
        var result = Redacted(source);
        var (before, after) = (PdfDocument.Open(source).Store, PdfDocument.Open(result.Pdf).Store);
        var (old, written) = (EmbeddedFonts(before)[0], EmbeddedFonts(after)[0]);
        Assert.Equal(Drawn(before, old, shown), Drawn(after, written, shown));
        Assert.Equal(Pixels(source), Pixels(result.Pdf));
        var (outlines, left) = (Outlines(before, old), Outlines(after, written));
        Assert.True(outlines.Skip(1).All(o => o.Length > 0));
        Assert.All(glyphs ?? [.. Enumerable.Range(0, outlines.Count)], g => Assert.Equal(outlines[g], left[g]));
        Assert.All(gone, g => Assert.Equal(string.Empty, left[g]));
        if (before.Get(old, "Subtype") is PdfName { Value: "Type0" })
        {
            Assert.All(cids ?? [.. Enumerable.Range(0, 300)], c => Assert.Equal(Metrics(before, old, c), Metrics(after, written, c)));
        }

        return result;
    }

    internal static byte[] Keyed(int charsetFormat = 0) => GeneratedFonts.Compact([.. Enumerable.Range(1, GlyphCount - 1).Select(Cid).Select(c => c.ToString(CultureInfo.InvariantCulture))], true, charsetFormat);

    // In the fonts with identifiers of these tests, glyph g has the identifier 3 g + 2.
    private static int Cid(int glyph) => (3 * glyph) + 2;

    private static byte[] Named(IReadOnlyList<int>? codes = null, int encodingFormat = 0, int charsetFormat = 0) => GeneratedFonts.Compact(Names, false, charsetFormat, codes, encodingFormat);

    // Glyphs 1 to 26 are A to Z, 27 to 34 a to h, then a sign, a dotless i, two names without a meaning, an i and another A.
    internal static readonly string[] Names =
        [.. Enumerable.Range(0, 26).Select(i => ((char)('A' + i)).ToString()), .. "abcdefgh".Select(c => c.ToString()), "acute", "dotlessi", "zz1", "zz2", "i"];

    internal const string Widths = "/DW 700 /DW2 [800 -900] /W [2 [300 310 320 330 340 350 360 370] 11 60 410 65 [500] 0 1 220] /W2 [2 [-500 100 700 -510 110 710] 5 80 -600 150 750]";

    [Theory]
    [InlineData("UniJIS-UTF16-H", "0024", "0041")]
    [InlineData("UniJIS-UTF16-V", "0024", "0041")]
    [InlineData("90ms-RKSJ-H", "24", "41")]
    [InlineData("90ms-RKSJ-V", "8140", "41")]
    [InlineData("KSCms-UHC-H", "B0A1", "0041")]
    [InlineData("KSCms-UHC-HW-V", "B0A1", "0041")]
    public void A_font_read_through_a_map_of_the_format_keeps_every_letter_and_width(string map, string shown, string removed)
    {
        foreach (var (kind, file, program, entries) in new[]
        {
            ("CIDFontType0", "FontFile3", Keyed(), "/Subtype /CIDFontType0C"),
            ("CIDFontType0", "FontFile3", Named(), "/Subtype /CIDFontType0C"),
            ("CIDFontType0", "FontFile3", FontPrograms.OpenType(Keyed()), "/Subtype /OpenType"),
            ("CIDFontType2", "FontFile2", GeneratedFonts.TrueType(GlyphCount), ""),
        })
        {
            foreach (var letters in new[] { "", "/ToUnicode 12 0 R" })
            {
                var source = Document(Type0("/" + map, letters), Descendant(kind, file, Widths), program, entries, shown, removed, NoFont,
                    Raw("", TwoByteSpace + $"2 beginbfchar <{shown}> <0058> <{removed}> <0059> endbfchar"));

                var result = AssertKept(source, shown, null, null, []);

                var store = PdfDocument.Open(result.Pdf).Store;
                Assert.Equal(map, ((PdfName)store.Get(EmbeddedFonts(store)[0], "Encoding")!).Value);
                if (letters.Length > 0)
                {
                    Assert.Equal("X", PdfCMap.Parse(store.DecodeBytes((PdfStream)store.Get(EmbeddedFonts(store)[0], "ToUnicode")!)).ToUnicode(Convert.ToUInt32(shown, 16)));
                }
            }
        }
    }

    [Fact]
    public void A_compact_font_and_a_TrueType_font_that_keep_all_their_letters_are_reported_alike()
    {
        // With widths, where the removed letters lie is a guess: both say so.
        foreach (var (letters, metrics, isGuess) in new[] { ("", Widths, true), ("/ToUnicode 12 0 R", Widths, true), ("", "/DW 700", false), ("/ToUnicode 12 0 R", "/DW 700", false) })
        {
            var map = Raw("", TwoByteSpace + "2 beginbfchar <0024> <0058> <0041> <0059> endbfchar");
            var gaps = new[]
            {
                Document(Type0("/UniJIS-UTF16-H", letters), Descendant("CIDFontType0", "FontFile3", metrics), Keyed(), "/Subtype /CIDFontType0C", "0024", "0041", NoFont, map),
                Document(Type0("/UniJIS-UTF16-H", letters), Descendant("CIDFontType2", "FontFile2", metrics), GeneratedFonts.TrueType(GlyphCount), "", "0024", "0041", NoFont, map),
            }.Select(source => Redacted(source).GapDetails.Select(g => g.Code).ToList()).ToList();

            Assert.Equal(gaps[1], gaps[0]);
            Assert.Equal(isGuess, gaps[0].Contains("RedactTextMayRemainUnderArea"));
        }
    }

    // The map, the codes shown and removed, then the identifier of the code shown (-1 when the map leaves a doubt) and of the one removed.
    [Theory]
    [InlineData(TwoByteSpace + "1 begincidrange <0040> <0060> 5 endcidrange", "0043", "0046", 8, 11)]
    [InlineData("2 begincodespacerange <20> <7F> <8000> <FFFF> endcodespacerange 2 begincidchar <43> 8 <8001> 11 endcidchar", "43", "8001", 8, 11)]
    [InlineData("2 begincodespacerange <40> <7F> <0000> <1FFF> endcodespacerange 2 begincidchar <43> 8 <0043> 11 endcidchar 1 begincidchar <0044> 14 endcidchar", "430043", "0044", -1, -1)]
    [InlineData("/Identity-H usecmap 1 begincidchar <0043> 8 endcidchar", "0043", "000B", 8, 11)]
    [InlineData("/Identity-V usecmap", "0008", "000B", 8, 11)]
    [InlineData(TwoByteSpace + "1 beginnotdefrange <0000> <00FF> 8 endnotdefrange 1 begincidchar <0044> 11 endcidchar", "0043", "0044", 8, 11)]
    [InlineData(TwoByteSpace + "1 begincidchar <0044> 11 endcidchar", "0008", "0044", -1, -1)]
    [InlineData(TwoByteSpace + "2 begincidchar <0043> 8 <0043> 14 endcidchar 1 begincidchar <0044> 11 endcidchar", "0043", "0044", -1, -1)]
    [InlineData(TwoByteSpace + "/UniJIS-UTF16-H usecmap 1 begincidchar <0044> 11 endcidchar", "0043", "0044", -1, -1)]
    [InlineData("/90ms-RKSJ-V usecmap", "0043", "0044", -1, -1)]
    [InlineData("2 begincidchar <43> 8 <44> 11 endcidchar", "43", "44", -1, -1)]
    [InlineData(TwoByteSpace + "1 begincidrange <0040> <0060> 2147483000 endcidrange", "0043", "0046", -1, -1)]
    [InlineData("no map at all", "0008", "000B", -1, -1)]
    public void A_font_with_its_own_map_keeps_the_letters_shown_and_all_of_them_in_doubt(string map, string shown, string removed, int cid, int gone)
    {
        foreach (var isKeyed in new[] { true, false })
        {
            var source = Document(Type0(FirstObject), Descendant("CIDFontType0", "FontFile3", Widths), isKeyed ? Keyed(2) : Named(), "/Subtype /CIDFontType0C", shown, removed, NoFont, Raw("/Type /CMap /CMapName /Test", map));
            int Glyph(int number) => isKeyed ? (number - 2) / 3 : number;

            AssertKept(source, shown, cid < 0 ? null : [Glyph(cid)], cid < 0 ? null : [cid], gone < 0 ? [] : [Glyph(gone)]);
        }
    }

    [Theory]
    [InlineData("13 0 R", 8, 11)]
    [InlineData("/Identity-H", 67, 11)]
    [InlineData("/UniJIS-UTF16-H", -1, -1)]
    [InlineData("14 0 R", -1, -1)]
    public void A_map_that_completes_another_is_read_with_it(string parent, int cid, int gone)
    {
        var source = Document(Type0(FirstObject), Descendant("CIDFontType2", "FontFile2", "/CIDToGIDMap 15 0 R " + Widths), GeneratedFonts.TrueType(GlyphCount), "", "0043", "0044", NoFont,
            Raw($"/Type /CMap /CMapName /Test /UseCMap {parent}", "1 begincidchar <0044> 11 endcidchar"),
            Raw("/Type /CMap /CMapName /Parent", TwoByteSpace + "1 begincidrange <0040> <0050> 5 endcidrange"),
            Raw("/Type /CMap /CMapName /Loop /UseCMap 14 0 R", TwoByteSpace),
            RawPdf.Stream("", [.. Enumerable.Range(0, 100).SelectMany(c => new[] { (byte)0, (byte)((c % 38) + 1) })]));

        // A child replaces the codes of its parent: the one removed has two readings with the first parent, the one shown has one.
        AssertKept(source, "0043", cid < 0 ? null : [(cid % 38) + 1], cid < 0 ? null : [cid], gone < 0 ? [] : [(gone % 38) + 1]);
    }

    [Theory]
    [InlineData("CIDFontType0", true, "/CIDToGIDMap /Identity", false)]
    [InlineData("CIDFontType2", true, "", false)]
    [InlineData("CIDFontType0", true, "/CIDToGIDMap 12 0 R", false)]
    [InlineData("CIDFontType0", false, "/CIDToGIDMap 12 0 R", false)]
    [InlineData("CIDFontType0", false, "/CIDToGIDMap /Identity", true)]
    [InlineData("CIDFontType2", false, "", true)]
    public void A_compact_font_with_a_list_of_glyphs_keeps_all_its_letters_where_viewers_disagree(string kind, bool isKeyed, string map, bool isKnown)
    {
        var source = Document(Type0("/Identity-H"), Descendant(kind, "FontFile3", map + Widths), isKeyed ? Keyed() : Named(), "/Subtype /CIDFontType0C", "0008", "000B", NoFont,
            RawPdf.Stream("", [.. Enumerable.Range(0, 100).SelectMany(c => new[] { (byte)0, (byte)((c + 7) % GlyphCount) })]));

        AssertKept(source, "0008", isKnown ? [8] : null, [8], isKnown ? [11] : []);
    }

    [Theory]
    [InlineData("CIDFontType2", "/CIDToGIDMap 12 0 R", true)]
    [InlineData("CIDFontType0", "/CIDToGIDMap 12 0 R", false)]
    [InlineData("CIDFontType2", "/CIDToGIDMap 13 0 R", false)]
    public void A_TrueType_font_with_a_list_of_glyphs_keeps_those_shown(string kind, string map, bool isKnown)
    {
        var glyphs = Enumerable.Range(0, 100).SelectMany(c => new[] { (byte)0, (byte)((c + 7) % GlyphCount) }).ToArray();
        var damaged = Deflated(System.Text.Encoding.Latin1.GetString(glyphs));
        var source = Document(Type0("/Identity-H"), Descendant(kind, "FontFile2", map + Widths), GeneratedFonts.TrueType(GlyphCount), "", "0008", "000B", NoFont,
            RawPdf.Stream("", glyphs), RawPdf.Stream("/Filter /FlateDecode", damaged[..^12]));

        AssertKept(source, "0008", isKnown ? [15] : null, [8], isKnown ? [18] : []);
    }

    [Fact]
    public void An_identifier_that_a_compact_font_does_not_have_keeps_the_glyph_of_the_same_number()
    {
        var source = Document(Type0("/Identity-H"), Descendant("CIDFontType0", "FontFile3", Widths), Keyed(), "/Subtype /CIDFontType0C", "00080007", "000B", NoFont);

        AssertKept(source, "00080007", [2, 7], [7, 8], [3]);
    }

    // The encoding of a simple font, the program, the codes shown and removed, the glyphs of the first (none: all) and of the second.
    public static TheoryData<string, string, string, string, int[], int[]> SimpleFonts() => new()
    {
        { "/Encoding /WinAnsiEncoding", "named", "4142", "4344", [1, 2], [3, 4] },
        { "/Encoding /WinAnsiEncoding", "named", "5A", "4344", [26], [3, 4] },
        { "/Encoding /WinAnsiEncoding", "coded", "4142", "4344", [1, 2], [3, 4] },
        { "/Encoding /WinAnsiEncoding", "keyed", "4142", "4344", [], [] },
        { "/Encoding /MacExpertEncoding", "named", "4142", "4344", [], [] },
        { "/Encoding << /Type /Encoding /Differences [65 /C /zz1] >>", "named", "4142", "4344", [3, 37], [4, 38] },
        { "/Encoding << /Type /Encoding /Differences [65 /absent12 /B] >>", "named", "4142", "4344", [], [] },
        { "/Encoding << /Type /Encoding /Differences [65 /uni0043 /B] >>", "named", "4142", "4445", [2, 3], [4, 5] },
        { "", "coded", "0001", "0203", [1, 2], [3, 4] },
        { "", "ranged", "0001", "0203", [1, 2], [3, 4] },
        { "", "supplemented", "32", "0203", [1], [3, 4] },
        { "", "expert", "4142", "4344", [], [] },
        { "", "unlisted", "4142", "4344", [], [] },
        { "/Encoding /StandardEncoding", "named", "4181", "4344", [], [] },
        { "/Encoding /WinAnsiEncoding", "named", "ED", "4344", [35, 36, 39], [3, 4] },
        { "/Subtype /TrueType /Encoding /WinAnsiEncoding", "named", "4142", "4344", [], [] },
    };

    [Theory]
    [MemberData(nameof(SimpleFonts))]
    public void A_simple_font_keeps_the_letters_shown_and_all_of_them_in_doubt(string encoding, string program, string shown, string removed, int[] glyphs, int[] gone)
    {
        var codes = Enumerable.Range(0, GlyphCount - 1).ToList();
        var data = program switch { "coded" => Named(codes), "ranged" => Named(codes, 1, 1), "supplemented" => Named(codes, 128), "expert" => Named([]), "unlisted" => Named(charsetFormat: -1), "keyed" => Keyed(), _ => Named() };
        var subtype = encoding.Contains("/Subtype", StringComparison.Ordinal) ? "" : "/Subtype /Type1";
        var font = $"<< /Type /Font {subtype} /BaseFont /Test {encoding} /FirstChar 0 /LastChar 255 /Widths [{string.Join(' ', Enumerable.Range(0, 255).Select(c => c == 90 ? "null" : (300 + c).ToString(CultureInfo.InvariantCulture)))}] /FontDescriptor 10 0 R >>";
        var source = Document(font, "<< /Type /FontDescriptor /FontName /Test /Flags 4 /MissingWidth 432 /FontFile3 11 0 R >>", data, "/Subtype /Type1C", shown, removed);

        AssertKept(source, shown, glyphs.Length == 0 ? null : glyphs, null, gone);
    }

    [Fact]
    public void A_damaged_compact_font_stays_as_it_is_and_that_is_said()
    {
        byte[] font = [1, 0, 4, 1, 0, 9, 1];
        var source = Document(Type0("/Identity-H"), Descendant("CIDFontType0", "FontFile3", Widths), font, "/Subtype /CIDFontType0C", "0008", "000B");
        var wrapped = Document(Type0("/Identity-H"), Descendant("CIDFontType0", "FontFile3", Widths), FontPrograms.OpenType(font), "/Subtype /OpenType", "0008", "000B");

        Assert.Null(DrawnGlyphs.Compact(font, [], _ => { }));
        Assert.All([source, wrapped], s => Assert.Contains(Redacted(s).GapDetails, g => g.Code == "RedactUnreadableContentKept"));
    }

    [Fact]
    public void A_code_shown_is_never_given_to_an_emptied_letter()
    {
        // Glyph 1 has the code 0, which the letters that leave must not take.
        var source = Document("<< /Type /Font /Subtype /Type1 /BaseFont /Test /FontDescriptor 10 0 R /FirstChar 0 /LastChar 3 /Widths [500 500 500 500] >>", "<< /Type /FontDescriptor /FontName /Test /Flags 4 /FontFile3 11 0 R >>",
            Named([.. Enumerable.Range(0, GlyphCount - 1)]), "/Subtype /Type1C", "00", "0102");

        var store = PdfDocument.Open(AssertKept(source, "00", [1], null, [2, 3]).Pdf).Store;

        Assert.Equal("A", new CffFont(store.DecodeBytes((PdfStream)store.Get(store.Get<PdfDictionary>(EmbeddedFonts(store)[0], "FontDescriptor"), "FontFile3")!)).BuiltInEncoding![0]);
    }

    // The second font that draws with the same program, its codes, and the glyphs kept with those of the first (none: all).
    [Theory]
    [InlineData("<< /Type /Font /Subtype /Type0 /BaseFont /Test /Encoding /Identity-H /DescendantFonts [10 0 R] >>", "0009", new[] { 8, 9 })]
    [InlineData("<< /Type /Font /Subtype /Type0 /BaseFont /Test /Encoding /UniJIS-UTF16-H /DescendantFonts [10 0 R] >>", "0009", new int[0])]
    [InlineData("<< /Type /Font /Subtype /Type1 /BaseFont /Test /Encoding /WinAnsiEncoding /FirstChar 65 /LastChar 66 /Widths [500 500] /FontDescriptor << /Type /FontDescriptor /FontName /Test /Flags 4 /FontFile3 11 0 R >> >>", "4142", new[] { 1, 2, 8 })]
    public void Fonts_that_share_a_program_keep_the_letters_of_each_other_wherever_they_are_drawn(string second, string shown, int[] glyphs)
    {
        var text = $"BT /F4 20 Tf 60 100 Td <{shown}> Tj ET";
        foreach (var (place, resources, extra) in new (string, string, object)[]
        {
            (text, "", NoFont),
            ("/X1 Do", "/XObject << /X1 12 0 R >>", Raw(FormHead + "/Resources << /Font << /F4 9 0 R >> >>", text)),
            ("/Pattern cs /P1 scn 0 0 200 200 re f", "/Pattern << /P1 12 0 R >>", Raw("/Type /Pattern /PatternType 1 /PaintType 1 /TilingType 1 /BBox [0 0 200 200] /XStep 200 /YStep 200 /Resources << /Font << /F4 9 0 R >> >>", text)),
            ("", "/Unused 12 0 R", Raw(FormHead + "/Resources << /Font << /F4 9 0 R >> >>", text)),
        })
        {
            var note = place.Length == 0 ? "/Annots [<< /Type /Annot /Subtype /Stamp /Rect [0 0 200 200] /F 4 /AP << /N 12 0 R >> >>]" : "";
            var source = TwoPages("BT /F1 5 Tf 60 20 Td (TOPSECRET) Tj ET BT /F3 5 Tf 10 40 Td <000B> Tj ET", "BT /F3 20 Tf 60 150 Td <0008> Tj ET\n" + place, Fonts.Replace("/Font", resources + " /Font", StringComparison.Ordinal),
                [Type0("/Identity-H"), second, Descendant("CIDFontType0", "FontFile3", Widths), RawPdf.Stream("/Subtype /CIDFontType0C", Named()), extra], page2: note);

            AssertKept(source, "0008", glyphs.Length == 0 ? null : glyphs, [8], glyphs.Length == 0 ? [] : [11]);
        }
    }

    [Theory]
    [InlineData("/Encoding /WinAnsiEncoding")]
    [InlineData("/Encoding << /Type /Encoding /BaseEncoding /WinAnsiEncoding >>")]
    [InlineData("/Encoding << /Type /Encoding /BaseEncoding /WinAnsiEncoding /Differences [66 /zz] >>")]
    public void A_drawing_named_after_a_letter_of_the_base_encoding_stays(string encoding)
    {
        var font = $"<< /Type /Font /Subtype /Type3 /FontBBox [0 0 1000 1000] /FontMatrix [0.001 0 0 0.001 0 0] {encoding} /FirstChar 65 /LastChar 67 /Widths [900 910 920] /CharProcs << /A 10 0 R /C 11 0 R /zz 12 0 R >> /Resources << >> >>";
        var source = TwoPages(SecretText + " BT /F3 5 Tf 10 40 Td (C) Tj ET", "BT /F3 20 Tf 60 150 Td (A) Tj ET", Fonts, [font, NoFont, Raw("", "900 0 d0 0 0 500 500 re f"), Raw("", "920 0 d0 0 0 700 700 re f"), Raw("", "910 0 d0 0 0 300 300 re f")]);

        var result = Redacted(source);

        var store = PdfDocument.Open(result.Pdf).Store;
        var written = store.ObjectNumbers.Select(n => store.Resolve(new PdfReference(n, 0))).OfType<PdfDictionary>().Single(d => store.Get(d, "Subtype") is PdfName { Value: "Type3" });
        Assert.Equal(["A"], store.Get<PdfDictionary>(written, "CharProcs")!.Entries.Select(e => e.Key));
        Assert.Contains(Pixels(source), b => b < 128);
        Assert.Equal(Pixels(source), Pixels(result.Pdf));
    }

    /// <summary>Whatever the font, its map and the text, every letter a page still draws has the same outline and the same width.</summary>
    [Fact]
    public void Every_letter_still_drawn_has_the_same_shape_and_width_whatever_the_font()
    {
        var (known, doubtful) = (0, 0);
        for (var seed = 0; seed < 400; seed++)
        {
            var random = new Random(seed);
            var (source, shown, glyphs, cids, gone) = AnyDocument(random);
            try
            {
                AssertKept(source, shown, glyphs, cids, gone);
            }
            catch (Exception exception) when (exception is Xunit.Sdk.XunitException)
            {
                Assert.Fail($"seed {seed}: {exception.Message}");
            }

            (known, doubtful) = glyphs is null ? (known, doubtful + 1) : (known + 1, doubtful);
        }

        Assert.True(known > 100 && doubtful > 100, $"{known} known, {doubtful} doubtful");
    }

    private static (byte[] Source, string Shown, int[]? Glyphs, int[]? Cids, int[] Gone) AnyDocument(Random random)
    {
        // Two groups of glyphs: those of the page that stays, those of the text that leaves.
        var order = Enumerable.Range(1, GlyphCount - 1).ToArray();
        random.Shuffle(order);
        var (kept, gone) = (order[..random.Next(1, 6)], order[6..random.Next(7, 12)]);
        var program = random.Next(3);
        var list = program == 2 && random.Next(2) == 0 ? Enumerable.Range(0, GlyphCount).ToArray() : null;
        if (list is not null)
        {
            random.Shuffle(list.AsSpan(1));
        }

        int Identifier(int glyph) => program == 0 ? Cid(glyph) : list is null ? glyph : Array.IndexOf(list, glyph);
        var map = random.Next(5);
        var shift = random.Next(1, 200);
        int Code(int glyph) => map switch { 0 => Identifier(glyph), 1 => 0x4000 + (glyph * 7), 2 => shift + Identifier(glyph), 3 => 0x80 + glyph, _ => 0x3000 + glyph };
        string Hex(int[] glyphs) => string.Concat(glyphs.Select(g => Code(g).ToString(map == 3 ? "X2" : "X4", CultureInfo.InvariantCulture)));
        var isKnown = map is 0 or 2 or 3;
        var encoding = map switch { 0 => random.Next(2) == 0 ? "/Identity-H" : "/Identity-V", 1 => "/" + Predefined[random.Next(Predefined.Length)], _ => FirstObject };
        var vertical = $"/WMode {random.Next(2)} def ";
        var own = vertical + map switch
        {
            2 => TwoByteSpace + $"1 begincidrange <{shift:X4}> <{shift + 0x100:X4}> 0 endcidrange",
            3 => $"1 begincodespacerange <80> <FF> endcodespacerange {GlyphCount} begincidchar {string.Join(' ', Enumerable.Range(0, GlyphCount).Select(g => $"<{0x80 + g:X2}> {Math.Max(0, Identifier(g))}"))} endcidchar",
            _ => $"/{Predefined[random.Next(Predefined.Length)]} usecmap " + TwoByteSpace + $"1 begincidrange <3000> <3010> 4 endcidrange",
        };
        var letters = random.Next(2) == 0 ? "" : "/ToUnicode 13 0 R";
        var (kind, file, data, entries) = program switch
        {
            0 => ("CIDFontType0", "FontFile3", Keyed(random.Next(3)), "/Subtype /CIDFontType0C"),
            1 => ("CIDFontType0", "FontFile3", Named(charsetFormat: random.Next(3)), "/Subtype /CIDFontType0C"),
            _ => ("CIDFontType2", "FontFile2", GeneratedFonts.TrueType(GlyphCount), ""),
        };
        if (program < 2 && random.Next(3) == 0)
        {
            (data, entries) = (FontPrograms.OpenType(data), "/Subtype /OpenType");
        }

        var widths = $"/DW {random.Next(300, 900)} /DW2 [{random.Next(600, 900)} {-random.Next(500, 1000)}] /W [{random.Next(20)} [{string.Join(' ', Enumerable.Range(0, 30).Select(_ => random.Next(200, 900)))}] {random.Next(50, 60)} {random.Next(60, 120)} {random.Next(200, 900)}] "
            + $"/W2 [{random.Next(20)} [{string.Join(' ', Enumerable.Range(0, 30).Select(_ => -random.Next(100, 900)))}] {random.Next(50, 60)} {random.Next(60, 120)} -700 {random.Next(500)} {random.Next(900)}] ";
        var glyphMap = list is null ? [] : list.SelectMany(g => new[] { (byte)0, (byte)g }).ToArray();
        var source = Document(Type0(encoding, letters), Descendant(kind, file, widths + (list is null ? "" : "/CIDToGIDMap 14 0 R")), data, entries, Hex(kept), Hex(gone), NoFont,
            Raw("/Type /CMap /CMapName /Any", own), Raw("", TwoByteSpace + $"1 beginbfrange <0000> <00FF> <0041> endbfrange"), RawPdf.Stream("", glyphMap));
        return (source, Hex(kept), isKnown ? kept : null, isKnown ? [.. kept.Select(Identifier)] : null, isKnown ? gone : []);
    }
}
