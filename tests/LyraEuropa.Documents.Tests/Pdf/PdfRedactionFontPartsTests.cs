// SPDX-License-Identifier: EUPL-1.2
using System.Text;
using LyraEuropa.Documents.Fonts;
using LyraEuropa.Documents.Pdf;
using LyraEuropa.Documents.Pdf.Editing;
using LyraEuropa.Documents.Pdf.Objects;
using LyraEuropa.Documents.Pdf.Reading;
using LyraEuropa.Documents.Pdf.Rendering.Fonts;
using LyraEuropa.Documents.Pdf.Text;
using static LyraEuropa.Documents.Tests.Pdf.PdfRedactionLetterShapeTests;
using static LyraEuropa.Documents.Tests.Pdf.RedactionPdf;

namespace LyraEuropa.Documents.Tests.Pdf;

/// <summary>A glyph may draw others: a redaction keeps those too, whatever the format says it with. What a font holds beside its glyphs
/// is written again from what is read of it, so that no removed text stays there without being said.</summary>
public sealed class PdfRedactionFontPartsTests
{
    // Glyphs of the named font: A is 1, B is 2, the acute accent 35, zz1 37, zz2 38. Codes 65, 66 and 194 of the standard encoding.
    private const int Acute = 35;
    private const int Accented = 37;
    private const int Other = 38;
    private const string Whole = "120 60 65 194 endchar";
    private const string CompactEntries = "/Subtype /CIDFontType0C";
    private const string Descriptor = "<< /Type /FontDescriptor /FontName /Test /Flags 4 /MissingWidth 432 /FontFile3 11 0 R >>";

    private static byte[] Compact(string program, string other = Whole, string? missing = null, string[]? shared = null, string[]? own = null)
    {
        var programs = new Dictionary<int, string> { [Accented] = program, [Other] = other };
        if (missing is not null)
        {
            programs[0] = missing;
        }

        return GeneratedFonts.Compact(Names, false, programs: programs, shared: shared, own: own);
    }

    private static string Simple(string differences) =>
        $"<< /Type /Font /Subtype /Type1 /BaseFont /Test /Encoding << /Type /Encoding /Differences [{differences}] >> /FirstChar 1 /LastChar 9 /Widths [500 500 500 500 500 500 500 500 500] /FontDescriptor 10 0 R >>";

    private static byte[] Program(byte[] pdf, string key)
    {
        var store = PdfDocument.Open(pdf).Store;
        return store.DecodeBytes((PdfStream)store.Get(store.Get<PdfDictionary>(Owner(store, EmbeddedFonts(store)[0]), "FontDescriptor"), key)!);
    }

    private static PdfObject? Entry(byte[] pdf, string key)
    {
        var store = PdfDocument.Open(pdf).Store;
        return store.Get(Owner(store, EmbeddedFonts(store)[0]), key);
    }

    private static bool Contains(byte[] data, string text) => data.AsSpan().IndexOf(Encoding.ASCII.GetBytes(text)) >= 0;

    private static List<string> Codes(PdfRedactionResult result) => [.. result.GapDetails.Select(g => g.Code)];

    // How a compact font says that a letter is made of A and an acute accent, and the glyphs of that letter.
    public static TheoryData<string, string, string[]?, string[]?, int[]> Accents() => new()
    {
        { Whole, Whole, null, null, [Accented, 1, Acute] },
        { "25 " + Whole, Whole, null, null, [Accented, 1, Acute] },
        { "120 60 65 194", Whole, null, null, [Accented, 1, Acute] },
        { "-107 callgsubr", Whole, [Whole], null, [Accented, 1, Acute] },
        { "120 -107 callsubr endchar", Whole, null, ["60 -106 callsubr return", "65 194 return"], [Accented, 1, Acute] },
        { "25 0 10 hstem 0 10 vstem 20 10 hintmask #E0 " + Whole, Whole, null, null, [Accented, 1, Acute] },
        { "0 10 hstemhm 0 10 vstemhm cntrmask #C0 100 0 rmoveto 1 2 3 4 5 6 7 hflex " + Whole, Whole, null, null, [Accented, 1, Acute] },
        { "120.0 60.5 65.0 194.0 endchar", Whole, null, null, [Accented, 1, Acute] },
        { "0 0 66 65 endchar", Whole, null, null, [Accented, 2, 1] },
    };

    [Theory]
    [MemberData(nameof(Accents))]
    public void A_compact_letter_made_of_two_others_keeps_both(string program, string other, string[]? shared, string[]? own, int[] glyphs)
    {
        var font = Compact(program, other, null, shared, own);

        // A simple font whose name for the letter says nothing, then glyph numbers.
        AssertKept(Document(Simple("1 /zz1 /C /D /E"), Descriptor, font, "/Subtype /Type1C", "0102", "0304"), "0102", [.. glyphs, 3], null, [4, 5]);
        AssertKept(Document(Type0("/Identity-H"), Descendant("CIDFontType0", "FontFile3", Widths), font, CompactEntries, "00250003", "00040005"), "00250003", [.. glyphs, 3], [Accented, 3], [4, 5]);
        AssertKept(Document(Type0("/Identity-H"), Descendant("CIDFontType0", "FontFile3", Widths), FontPrograms.OpenType(font), "/Subtype /OpenType", "00250003", "00040005"), "00250003", [.. glyphs, 3], [Accented, 3], [4, 5]);
    }

    [Fact]
    public void A_compact_letter_made_of_letters_made_of_others_keeps_them_all()
    {
        // zz1 is made of B and the accent, and B of A and the accent.
        var font = GeneratedFonts.Compact(Names, false, programs: new Dictionary<int, string> { [Accented] = "10 20 66 194 endchar", [2] = Whole });

        AssertKept(Document(Type0("/Identity-H"), Descendant("CIDFontType0", "FontFile3", Widths), font, CompactEntries, "0025", "00040005"), "0025", [Accented, 2, 1, Acute], [Accented], [4, 5]);
    }

    // Programs that lead to no glyph for certain: a calculation, an unknown operator, a letter the font does not have, a code that
    // is none, too many operands, a subroutine that is not there, one that calls itself, an operator cut by the end, an operand cut too.
    [Theory]
    [InlineData("60 60 #0C #0A 60 65 194 endchar")]
    [InlineData("#02 " + Whole)]
    [InlineData("120 60 65 200 endchar")]
    [InlineData("120 60 65 31 endchar")]
    [InlineData("120 60 65.5 194 endchar")]
    [InlineData("120 60 300 194 endchar")]
    [InlineData("1 2 120 60 65 194 endchar")]
    [InlineData("10 0 rmoveto 1 120 60 65 194 endchar")]
    [InlineData("5 callsubr endchar")]
    [InlineData("callgsubr endchar")]
    [InlineData("-107 callgsubr endchar")]
    [InlineData("return")]
    [InlineData("10 10 hstemhm 10 10 hintmask")]
    [InlineData("100 0 rmoveto #1C #00")]
    public void A_compact_letter_that_cannot_be_followed_keeps_every_letter(string program)
    {
        // The other letter is one that everything draws: the pages show A.
        var font = Compact(program, shared: ["-107 callgsubr"]);
        var source = Document(Type0("/Identity-H"), Descendant("CIDFontType0", "FontFile3", Widths), font, CompactEntries, "00250003", "00040005");

        var written = new CffFont(Program(Redacted(source).Pdf, "FontFile3"));

        var before = new CffFont(font);
        Assert.All(Enumerable.Range(1, 26), g => Assert.Equal(before.Outline(g)!.Commands, written.Outline(g)!.Commands));
        Assert.Equal(Pixels(source), Pixels(Redacted(source).Pdf));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    public void A_letter_drawn_by_the_subroutines_of_its_private_part_is_followed(int choiceFormat)
    {
        var font = GeneratedFonts.Compact([.. Enumerable.Range(1, GlyphCount - 1).Select(g => g.ToString(System.Globalization.CultureInfo.InvariantCulture))], true,
            programs: new Dictionary<int, string> { [8] = "100 0 rmoveto -107 callsubr endchar" }, own: ["300 hlineto 300 vlineto -300 hlineto return"], choiceFormat: choiceFormat);

        AssertKept(Document(Type0("/Identity-H"), Descendant("CIDFontType0", "FontFile3", Widths), font, CompactEntries, "0008", "000B"), "0008", [8], [8], [11]);
    }

    [Theory]
    [InlineData(7, 3)]
    [InlineData(0, 4)]
    public void A_compact_font_with_a_part_of_an_unknown_kind_stays_as_it_is_and_that_is_said(int charsetFormat, int choiceFormat)
    {
        var font = GeneratedFonts.Compact(["1", "2", "3"], true, choiceFormat: choiceFormat);
        var place = (font[font.AsSpan().IndexOf([(byte)29]) + 3] << 8) | font[font.AsSpan().IndexOf([(byte)29]) + 4];
        font[place] = (byte)charsetFormat;

        var result = Redacted(Document(Type0("/Identity-H"), Descendant("CIDFontType0", "FontFile3", Widths), font, CompactEntries, "0001", "0002"));

        Assert.Equal(font, Program(result.Pdf, "FontFile3"));
        Assert.Contains("RedactUnreadableContentKept", Codes(result));
    }

    [Fact]
    public void Four_operands_in_a_font_without_names_keep_every_letter()
    {
        // Viewers do not agree on what they draw.
        var font = GeneratedFonts.Compact([.. Enumerable.Range(1, GlyphCount - 1).Select(g => g.ToString(System.Globalization.CultureInfo.InvariantCulture))], true, programs: new Dictionary<int, string> { [8] = "100 0 rmoveto 300 hlineto 300 vlineto -300 hlineto " + Whole });

        AssertKept(Document(Type0("/Identity-H"), Descendant("CIDFontType0", "FontFile3", Widths), font, CompactEntries, "0008", "000B"), "0008", null, [8], []);
    }

    [Fact]
    public void The_glyph_of_a_missing_letter_keeps_what_it_draws()
    {
        // Neither code 9 nor the identifier 200 has a glyph: viewers draw the first one, here made of A and the accent.
        var font = Compact(GeneratedFonts.Square(Accented), missing: Whole);
        foreach (var (source, isKnown) in new[]
        {
            (Document(Simple("1 /C /D /E"), Descriptor, font, "/Subtype /Type1C", "0109", "0203"), false),
            (Document(Type0("/Identity-H"), Descendant("CIDFontType0", "FontFile3", Widths), font, CompactEntries, "000300C8", "00040005"), true),
        })
        {
            var written = new CffFont(Program(Redacted(source).Pdf, "FontFile3"));

            var before = new CffFont(font);
            Assert.NotEmpty(before.Outline(0)!.Commands);
            Assert.All(new[] { 0, 1, 3, Acute }, g => Assert.Equal(before.Outline(g)!.Commands, written.Outline(g)!.Commands));
            Assert.Equal(isKnown, written.Outline(4)!.Commands.Count == 0);
            Assert.Equal(Pixels(source), Pixels(Redacted(source).Pdf));
        }
    }

    [Fact]
    public void An_accented_letter_is_drawn_with_both_its_parts()
    {
        // The same drawing with the letter, then with A and the accent moved by hand: 120 and 60 thousandths of 100 points.
        byte[] Page(string text) => TwoPages("", text, PdfRedactionLetterShapeTests.Fonts, [Type0("/Identity-H"), NoFont, Descendant("CIDFontType0", "FontFile3", "/DW 0"), RawPdf.Stream(CompactEntries, Compact(Whole))]);

        var whole = Pixels(Page("BT /F3 100 Tf 60 80 Td <0025> Tj ET"));

        Assert.NotEqual(Pixels(Page("BT /F3 100 Tf 60 80 Td <0001> Tj ET")), whole);
        Assert.Equal(Pixels(Page("BT /F3 100 Tf 60 80 Td <0001> Tj 12 6 Td <0023> Tj ET")), whole);
    }

    // A part of a composite glyph: the flags, the glyph, then what the flags announce.
    private static byte[] Part(int flags, int glyph, int size) => [(byte)(flags >> 8), (byte)flags, 0, (byte)glyph, .. new byte[size - 1], 0];

    [Fact]
    public void A_TrueType_letter_made_of_others_keeps_them_all_whatever_its_flags()
    {
        byte[] scale = [0x40, 0x00];
        byte[] composite =
        [
            .. Part(0x0022, 1, 2), .. Part(0x0023, 2, 4), .. Part(0x002A, 3, 2), .. scale, .. Part(0x0062, 4, 2), .. scale, .. scale,
            .. Part(0x00A2, 5, 2), .. scale, 0, 0, 0, 0, .. scale, .. Part(0x0E22, 6, 2), .. Part(0x0020, 7, 2), .. Part(0x0002, 21, 2),
        ];
        var font = GeneratedFonts.TrueType(GlyphCount, new Dictionary<int, byte[]> { [20] = composite, [21] = Part(0x0002, 22, 2) });
        var source = Document(Type0("/Identity-H"), Descendant("CIDFontType2", "FontFile2", Widths), font, "", "0014", "001E001F");

        AssertKept(source, "0014", [20, 1, 2, 3, 4, 5, 6, 7, 21, 22], [20], [30, 31]);
    }

    [Fact]
    public void A_TrueType_letter_whose_parts_are_cut_keeps_every_letter()
    {
        // One part, and the announce of another that is not there.
        var font = GeneratedFonts.TrueType(GlyphCount, new Dictionary<int, byte[]> { [20] = Part(0x0022, 1, 2) });
        var source = Document(Type0("/Identity-H"), Descendant("CIDFontType2", "FontFile2", Widths), font, "", "00140002", "001E001F");

        Assert.Equal(Tables(font)["glyf"], Tables(Program(Redacted(source).Pdf, "FontFile2"))["glyf"]);
    }

    [Fact]
    public void A_TrueType_font_with_more_glyphs_than_places_keeps_every_letter()
    {
        var tables = Tables(GeneratedFonts.TrueType(GlyphCount));
        tables["loca"] = tables["loca"][..^4];
        var source = Document(Type0("/Identity-H"), Descendant("CIDFontType2", "FontFile2", Widths), FontFileWriter.Write(tables), "", "00270002", "001E001F");

        Assert.Equal(tables["glyf"], Tables(Program(Redacted(source).Pdf, "FontFile2"))["glyf"]);
    }

    private static SortedDictionary<string, byte[]> Tables(byte[] font)
    {
        var tables = new SortedDictionary<string, byte[]>(StringComparer.Ordinal);
        for (var at = 12; at < 12 + (16 * font[5]); at += 16)
        {
            var (offset, length) = (Number(at + 8), Number(at + 12));
            tables[Encoding.ASCII.GetString(font, at, 4)] = font[offset..(offset + length)];
        }

        return tables;

        int Number(int at) => (font[at] << 24) | (font[at + 1] << 16) | (font[at + 2] << 8) | font[at + 3];
    }

    [Theory]
    [InlineData("binary")]
    [InlineData("pfb")]
    public void A_Type_1_letter_made_of_others_or_with_a_flex_keeps_its_shape(string packaging)
    {
        static byte[] P(string program) => CharStringAssembler.Type1(program);
        var (program, length1, length2) = FontPrograms.Type1(
            [P("3 0 callothersubr pop pop setcurrentpoint return"), P("0 1 callothersubr return"), P("0 2 callothersubr return"), P("return")],
            [
                (".notdef", P("0 500 hsbw endchar")),
                ("A", P("0 500 hsbw 100 0 rmoveto 300 hlineto 300 vlineto -300 hlineto closepath endchar")),
                ("acute", P("0 500 hsbw 100 500 rmoveto 100 hlineto 100 vlineto -100 hlineto closepath endchar")),
                ("g1", P("0 500 hsbw 0 40 20 65 194 seac")),
                ("g2", P("0 500 hsbw 100 0 rmoveto 1 callsubr 50 10 rmoveto 2 callsubr -40 0 rmoveto 2 callsubr 20 0 rmoveto 2 callsubr 20 0 rmoveto 2 callsubr 20 0 rmoveto 2 callsubr 20 0 rmoveto 2 callsubr 10 -10 rmoveto 2 callsubr 50 200 100 0 callsubr 300 vlineto -100 hlineto closepath endchar")),
            ],
            packaging: packaging);
        var lengths = packaging == "pfb" ? "" : $"/Length1 {length1} /Length2 {length2} /Length3 0";
        var source = Document(Simple("1 /g1 /g2 /A /acute"), Descriptor.Replace("FontFile3", "FontFile", StringComparison.Ordinal), program, lengths, "0102", "0304");

        var result = Redacted(source);

        Assert.Contains(Pixels(source), b => b < 128);
        Assert.Equal(Pixels(source), Pixels(result.Pdf));
        Assert.DoesNotContain("RedactUnreadableContentKept", Codes(result));
    }

    [Theory]
    [InlineData("/Resources << /Font << /F9 12 0 R >> >>", "")]
    [InlineData("", "/F9 12 0 R")]
    public void A_letter_drawn_with_the_font_of_another_place_stays(string own, string around)
    {
        // Without resources of its own, a drawing uses those of the page that shows it.
        var font = $"<< /Type /Font /Subtype /Type3 /FontBBox [0 0 1000 1000] /FontMatrix [0.001 0 0 0.001 0 0] /Encoding << /Differences [65 /a /b /c] >> /FirstChar 65 /LastChar 67 /Widths [900 910 920] /CharProcs << /a 10 0 R /b 11 0 R /c 11 0 R >> {own} >>";
        var source = TwoPages(SecretText + " BT /F3 5 Tf 10 40 Td (C) Tj ET", "BT /F3 20 Tf 60 150 Td (A) Tj ET", $"<< /Font << /F1 7 0 R /F3 8 0 R {around} >> >>",
        [
            font, NoFont, Raw("", "900 0 d0 BT /F9 1000 Tf <0025> Tj ET"), Raw("", "910 0 d0 BT /F9 1000 Tf <0004> Tj ET"), Type0("/Identity-H"), Descendant("CIDFontType0", "FontFile3", "/DW 500").Replace("11 0 R", "14 0 R", StringComparison.Ordinal),
            RawPdf.Stream(CompactEntries, Compact(Whole)),
        ]);
        source = Encoding.Latin1.GetBytes(Encoding.Latin1.GetString(source).Replace("/DescendantFonts [10 0 R]", "/DescendantFonts [13 0 R]", StringComparison.Ordinal));

        var result = Redacted(source);

        Assert.Contains(Pixels(source), b => b < 128);
        Assert.Equal(Pixels(source), Pixels(result.Pdf));
    }

    [Fact]
    public void A_drawing_whose_font_differs_from_one_page_to_another_is_reported()
    {
        const string Font = "<< /Type /Font /Subtype /Type3 /FontBBox [0 0 1000 1000] /FontMatrix [0.001 0 0 0.001 0 0] /Encoding << /Differences [65 /a] >> /FirstChar 65 /LastChar 65 /Widths [900] /CharProcs << /a 11 0 R >> >>";
        string Form(string name) => FormHead + $"/Resources << /Font << /F3 8 0 R /F9 << /Type /Font /Subtype /Type1 /BaseFont /{name} >> >> >>";
        byte[] Source(string second) => TwoPages(SecretText, "/X1 Do /X2 Do", "<< /Font << /F1 7 0 R >> /XObject << /X1 9 0 R /X2 10 0 R >> >>",
            [Font, Raw(Form("Helvetica"), "BT /F3 20 Tf 60 150 Td (A) Tj ET"), Raw(Form(second), second == "Helvetica" ? "" : "BT /F3 20 Tf 60 100 Td (A) Tj ET"), Raw("", "900 0 d0 BT /F9 1000 Tf (B) Tj ET")]);

        Assert.Contains("RedactUnreadableContentLeftOut", Codes(Redacted(Source("Courier"))));
        Assert.DoesNotContain("RedactUnreadableContentLeftOut", Codes(Redacted(Source("Helvetica"))));
    }

    [Theory]
    [InlineData("FontFile", CompactEntries)]
    [InlineData("FontFile2", CompactEntries)]
    [InlineData("FontFile", "")]
    public void A_program_is_read_for_what_it_is_wherever_it_stands(string key, string entries)
    {
        var program = entries.Length > 0 ? Compact(Whole) : GeneratedFonts.TrueType(GlyphCount);
        var source = Document(Type0("/Identity-H"), Descendant(entries.Length > 0 ? "CIDFontType0" : "CIDFontType2", key, Widths), [.. program, .. "Nom : ZURKQ"u8], entries, "0008", "000B");

        var written = Program(Redacted(source).Pdf, key);

        Assert.False(Contains(written, "ZURKQ"));
        Assert.Equal(Pixels(source), Pixels(Redacted(source).Pdf));
        if (entries.Length > 0)
        {
            Assert.Equal(new CffFont(program).Outline(8)!.Commands, new CffFont(written).Outline(8)!.Commands);
            Assert.Empty(new CffFont(written).Outline(11)!.Commands);
        }
        else
        {
            Assert.True(Tables(written)["glyf"].Length < Tables(program)["glyf"].Length);
        }
    }

    [Theory]
    [InlineData("/Identity-H")]
    [InlineData("/UniJIS-UTF16-H")]
    public void Nothing_but_glyph_numbers_stays_in_the_list_of_the_glyphs(string encoding)
    {
        // The numbers of 100 identifiers, some of no glyph, then text.
        byte[] glyphs = [.. Enumerable.Range(0, 100).SelectMany(c => new[] { (byte)(c == 50 ? 0x5A : 0), (byte)((c + 7) % GlyphCount) })];
        var source = Document(Type0(encoding), Descendant("CIDFontType2", "FontFile2", "/CIDToGIDMap 12 0 R /DW 500"), GeneratedFonts.TrueType(GlyphCount), "", "0008", "000B", NoFont,
            RawPdf.Stream("", [.. glyphs, .. "Nom : ZURKQ clos"u8]));

        var result = Redacted(source);

        var store = PdfDocument.Open(result.Pdf).Store;
        var written = store.DecodeBytes((PdfStream)Entry(result.Pdf, "CIDToGIDMap")!);
        (glyphs[100], glyphs[101]) = (0, 0);
        Assert.Equal(encoding == "/Identity-H" ? [.. new byte[16], 0, 15] : glyphs, written);
        Assert.Equal(Pixels(source), Pixels(result.Pdf));
    }

    [Fact]
    public void A_list_of_glyphs_shorter_than_the_font_stays_as_short_and_an_unknown_identifier_keeps_its_glyph()
    {
        // Past the end of the list, viewers draw the glyph of the same number or the first one.
        var map = RawPdf.Stream("", [.. Enumerable.Range(0, 10).SelectMany(c => new[] { (byte)0, (byte)(c < 5 ? c + 7 : 0) }), 0x5A]);
        byte[] Source(string encoding) => Document(Type0(encoding), Descendant("CIDFontType2", "FontFile2", "/CIDToGIDMap 12 0 R /DW 500"), GeneratedFonts.TrueType(GlyphCount), "", "0014", "0002", NoFont, map);

        var doubtful = Redacted(Source("/UniJIS-UTF16-H"));
        var known = Tables(Program(Redacted(Source("/Identity-H")).Pdf, "FontFile2"));

        Assert.Equal(20, PdfDocument.Open(doubtful.Pdf).Store.DecodeBytes((PdfStream)Entry(doubtful.Pdf, "CIDToGIDMap")!).Length);
        Assert.NotEqual(known["loca"][80..84], known["loca"][84..88]);
    }

    [Fact]
    public void The_list_of_glyphs_goes_as_far_as_the_larger_of_the_two_numbers_a_font_gives()
    {
        // The header says 5 glyphs, the outlines are 40; a font that gives none may have any.
        var tables = new SortedDictionary<string, byte[]>(StringComparer.Ordinal) { ["CFF "] = Compact(Whole), ["maxp"] = [0, 0, 0x50, 0, 0, 5] };
        byte[] List(byte[] program)
        {
            var result = Redacted(Document(Type0("/UniJIS-UTF16-H"), Descendant("CIDFontType2", "FontFile3", "/CIDToGIDMap 12 0 R /DW 500"), program, "/Subtype /OpenType", "0008", "000B", NoFont, RawPdf.Stream("", [0, 39, 0, 40, 0, 41])));
            return PdfDocument.Open(result.Pdf).Store.DecodeBytes((PdfStream)Entry(result.Pdf, "CIDToGIDMap")!);
        }

        Assert.Equal([0, 39, 0, 0, 0, 0], List(FontFileWriter.Write(tables)));
        Assert.Equal([0, 39, 0, 0, 0, 0], List(Compact(Whole)));
        Assert.Equal([0, 39, 0, 40, 0, 41], List([0, 1, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0]));
        Assert.Equal([0, 39, 0, 40, 0, 41], List([0, 1, 0, 0, 0, 9, 0, 0, 0, 0, 0, 0]));
    }

    [Fact]
    public void Glyph_numbers_that_spell_the_removed_text_are_reported()
    {
        // A font of so many glyphs that the bytes of a text are numbers of some.
        var tables = Tables(GeneratedFonts.TrueType(GlyphCount));
        (tables["maxp"][4], tables["maxp"][5]) = (0xFF, 0xFF);
        var program = FontFileWriter.Write(tables);
        PdfRedactionResult Result(string text) => Redacted(Document(Type0("/UniJIS-UTF16-H"), Descendant("CIDFontType2", "FontFile2", "/CIDToGIDMap 12 0 R /DW 500"), program, "", "0008", "000B", NoFont, RawPdf.Stream("", [.. new byte[80], .. Encoding.ASCII.GetBytes(text)])));

        Assert.Contains("RedactTextRemainsElsewhere", Codes(Result("Nom : TOPSECRET.")));
        Assert.DoesNotContain("RedactTextRemainsElsewhere", Codes(Result("Nom : PUBLISHED.")));
    }

    [Fact]
    public void The_widths_kept_in_doubt_are_written_from_what_is_read_of_them()
    {
        const string Entries = "/DW 700 /DW2 [800 -900 84 79 80] /W [(ZURKQ) 2 [300 (Z) 320 [90 85]] /Name 11 60 410 -5 [90] 70000 [85] 65535 [500 82] 80 70 82 90 90000 75 9 12 (Q) 84 79] "
            + "/W2 [2 [-500 100 700 -510 (Z) 710 90 85] 5 80 -600 150 750 84 79]";
        var source = Document(Type0("/UniJIS-UTF16-H"), Descendant("CIDFontType0", "FontFile3", Entries), Compact(Whole), CompactEntries, "0008", "000B");

        var result = Redacted(source);

        Assert.Equal("2 [300] 4 [320] 11 60 410 65535 [500] 90 65535 75", Text(Entry(result.Pdf, "W")));
        Assert.Equal("2 [-500 100 700 -510 0 710] 5 80 -600 150 750", Text(Entry(result.Pdf, "W2")));
        Assert.Equal("800 -900", Text(Entry(result.Pdf, "DW2")));
        AssertKept(source, "0008", null, null, []);
    }

    private static string Text(PdfObject? value) => string.Join(' ', ((PdfArray)value!).Items.Select(i => i is PdfArray list ? $"[{Text(list)}]" : PdfNumber.ValueOf(i).ToString(System.Globalization.CultureInfo.InvariantCulture)));

    [Theory]
    [InlineData("/Identity-H", false)]
    [InlineData("/UniJIS-UTF16-H", true)]
    public void A_compact_font_loses_what_no_part_of_it_holds_and_the_names_of_what_leaves(string encoding, bool isDoubtful)
    {
        // Glyph 38 leaves and has the removed text for name; bytes follow the font.
        string[] names = [.. Names[..37], "TOPSECRET", .. Names[38..]];
        foreach (var isWrapped in new[] { false, true })
        {
            byte[] Font(string[] list) => [.. GeneratedFonts.Compact(list, false), .. "Nom : ZURKQ clos"u8];
            byte[] Source(string[] list) => Document(Type0(encoding), Descendant("CIDFontType0", "FontFile3", "/DW 500"), isWrapped ? FontPrograms.OpenType(Font(list)) : Font(list), isWrapped ? "/Subtype /OpenType" : CompactEntries, "0008", "0026");

            var result = Redacted(Source(names));

            var written = Program(result.Pdf, "FontFile3");
            Assert.False(Contains(written, "ZURKQ"));
            Assert.Equal(isDoubtful, Contains(written, "TOPSECRET"));
            Assert.Equal(isDoubtful, Codes(result).Contains("RedactTextRemainsElsewhere"));
            Assert.DoesNotContain("RedactTextRemainsElsewhere", Codes(Redacted(Source(Names))));
            Assert.Equal(Pixels(Source(names)), Pixels(result.Pdf));
        }
    }

    [Fact]
    public void Bytes_between_the_parts_of_a_compact_font_are_cleared()
    {
        // The charset moves after a text: its place is the first number of the dictionary.
        var font = Compact(Whole);
        var top = font.AsSpan().IndexOf([(byte)29]);
        var place = (font[top + 3] << 8) | font[top + 4];
        var length = 1 + (2 * Names.Length);
        var moved = font.Length + 5;
        byte[] odd = [.. font, .. "ZURKQ"u8, .. font[place..(place + length)]];
        (odd[top + 3], odd[top + 4]) = ((byte)(moved >> 8), (byte)moved);
        "TOPSECRET"u8.CopyTo(odd.AsSpan(place));
        var source = Document(Type0("/Identity-H"), Descendant("CIDFontType0", "FontFile3", "/DW 500"), odd, CompactEntries, "0025", "000B");

        var written = Program(Redacted(source).Pdf, "FontFile3");

        Assert.Equal(odd.Length, written.Length);
        Assert.False(Contains(written, "ZURKQ") || Contains(written, "TOPSECRET"));
        Assert.Equal(new CffFont(odd).Outline(Accented)!.Commands, new CffFont(written).Outline(Accented)!.Commands);
    }

    [Fact]
    public void A_letter_read_only_inside_the_code_of_another_leaves_the_map()
    {
        // 815A is a letter of the page; 5A alone would be another one, that no page shows.
        byte[] Source(string entries) => Document(Type0("/90ms-RKSJ-H", "/ToUnicode 12 0 R"), Descendant("CIDFontType0", "FontFile3", "/DW 500"), Keyed(), CompactEntries, "815A8141", "42", NoFont,
            Raw("", "2 begincodespacerange <00> <80> <8100> <9FFF> endcodespacerange " + entries));

        var known = Letters(Redacted(Source("4 beginbfchar <815A> <0041> <8141> <0042> <5A> <005A006F0072006B> <42> <0043> endbfchar")));
        var unknown = Letters(Redacted(Source("3 beginbfchar <8141> <0042> <5A> <005A006F0072006B> <42> <0043> endbfchar")));

        Assert.Equal(("A", "B", null), (known.ToUnicode(0x815A), known.ToUnicode(0x8141), known.ToUnicode(0x5A)));

        // Without a letter of its own, the code may as well be 81, then 5A.
        Assert.Equal(("B", "Zork"), (unknown.ToUnicode(0x8141), unknown.ToUnicode(0x5A)));

        static PdfCMap Letters(PdfRedactionResult result)
        {
            var store = PdfDocument.Open(result.Pdf).Store;
            return PdfCMap.Parse(store.DecodeBytes((PdfStream)store.Get(EmbeddedFonts(store)[0], "ToUnicode")!));
        }
    }
}
