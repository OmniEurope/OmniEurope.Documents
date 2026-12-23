// SPDX-License-Identifier: EUPL-1.2
using System.Text;
using LyraEuropa.Documents.Fonts;
using LyraEuropa.Documents.Pdf;
using LyraEuropa.Documents.Pdf.Editing;
using LyraEuropa.Documents.Pdf.Objects;
using LyraEuropa.Documents.Pdf.Rendering.Fonts;
using static LyraEuropa.Documents.Tests.Pdf.PdfRedactionLetterShapeTests;
using static LyraEuropa.Documents.Tests.Pdf.RedactionPdf;

namespace LyraEuropa.Documents.Tests.Pdf;

/// <summary>The name of a glyph can spell a word, in more ways than one. A redaction says when a glyph it keeps is named after the
/// removed text, wherever the font writes that name, and says nothing of the names of letters.</summary>
public sealed class PdfRedactionGlyphNameTests
{
    private const string Similar = "RedactSimilarTextKept";
    private const string Letters = "/ToUnicode 12 0 R";
    private const int Named = 37;

    private static readonly object Map = Raw("", "1 begincodespacerange <00> <FF> endcodespacerange 2 beginbfchar <01> <0078> <02> <0079> endbfchar");

    // Every way to write TOPSECRET in the name of one glyph.
    public static TheoryData<string> Spellings() =>
    [
        "TOPSECRET",
        "T_O_P_S_E_C_R_E_T",
        "t_o_p_s_e_c_r_e_t.liga",
        "uni0054004F0050005300450043005200450054",
        "uni0054004f0050005300450043005200450054.alt",
        "u0054_u004F_u0050_u0053_u0045_u0043_u0052_u0045_u0054",
        "u000054_u00004F_uni0050_S_uni00450043_R_E_u0054.sc",
        "TOP_SECRET",
        "TOP_S_E_uni0043_RET.liga.ss01",
        "T.sc_O.sc_P.sc_S.sc_E.sc_C.sc_R.sc_E.sc_T.sc",
        "Tsmall_Osmall_Psmall_Ssmall_Esmall_Csmall_Rsmall_Esmall_Tsmall",
        "A.TOPSECRET",
        "A.T_O_P_S_E_C_R_E_T",
        "T.O.P.S.E.C.R.E.T",
        "TOP.SECRET",
        "TOP-SECRET",
        "T-O-P-S-E-C-R-E-T",
        "uni0054_004F_0050_0053_0045_0043_0052_0045_0054",
        "u0054u004Fu0050u0053u0045u0043u0052u0045u0054",
        "UNI0054004F0050005300450043005200450054",
        "TOPuni0053ECRET",
    ];

    internal static List<string> Codes(PdfRedactionResult result) => [.. result.GapDetails.Select(g => g.Code)];

    private static string[] With(string name) => [.. Names[..(Named - 1)], name, .. Names[Named..]];

    internal static string Simple(string kind, string names) =>
        $"<< /Type /Font /Subtype /{kind} /BaseFont /Test {names} /FirstChar 1 /LastChar 2 /Widths [500 500] /FontDescriptor 10 0 R {Letters} >>";

    internal static string Described(string file) => $"<< /Type /FontDescriptor /FontName /Test /Flags 4 /{file} 11 0 R >>";

    // The removed line, then a page that shows the code 1 of the font.
    internal static byte[] Source(string removed, string font, string descriptor, byte[] program, string entries, string shown = "01") =>
        TwoPages($"BT /F1 5 Tf 10 20 Td ({removed}) Tj ET", $"BT /F3 20 Tf 60 150 Td <{shown}> Tj ET", PdfRedactionLetterShapeTests.Fonts, [font, NoFont, descriptor, RawPdf.Stream(entries, program), Map]);

    private static byte[] CompactSource(string removed, string name) => Source(removed, Type0("/UniJIS-UTF16-H"), Descendant("CIDFontType0", "FontFile3", "/DW 500"), GeneratedFonts.Compact(With(name), false), "/Subtype /CIDFontType0C", "0008");

    private static byte[] TableSource(string removed, string name, bool isCut = false)
    {
        string[] names = ["zz1", name];
        byte[] list = [0, 2, 0, 0, .. new byte[28], 0, GlyphCount, .. Enumerable.Range(0, GlyphCount).SelectMany(g => new byte[] { 0, (byte)(g == 38 ? 3 : g == 37 ? 2 : 0) }), .. names.SelectMany(n => Encoding.ASCII.GetBytes(n).Prepend((byte)n.Length))];
        var font = GeneratedFonts.TrueType(GlyphCount);
        var tables = new SortedDictionary<string, byte[]>(StringComparer.Ordinal) { ["post"] = isCut ? list[..^1] : list };
        foreach (var tag in new[] { "glyf", "loca", "head", "hhea", "maxp", "hmtx" })
        {
            tables[tag] = DisplayedPrograms.Table(font, tag)!;
        }

        return Source(removed, Simple("TrueType", "/Encoding /WinAnsiEncoding"), Described("FontFile2"), FontFileWriter.Write(tables), "");
    }

    private static byte[] Type1Source(string removed, string name, string packaging = "binary")
    {
        static byte[] P(string program) => CharStringAssembler.Type1(program);
        var (program, length1, length2) = FontPrograms.Type1([P("return")],
            [(".notdef", P("0 500 hsbw endchar")), ("A", P("0 500 hsbw 100 0 rmoveto 300 hlineto 300 vlineto -300 hlineto closepath endchar")), (name, P("0 500 hsbw endchar"))], packaging: packaging);
        return Source(removed, Simple("Type1", "/Encoding << /Differences [1 /A] >>"), Described("FontFile"), program, packaging == "binary" ? $"/Length1 {length1} /Length2 {length2} /Length3 0" : "");
    }

    private static byte[] DifferencesSource(string removed, string name) =>
        Source(removed, Simple("Type1", $"/Encoding << /Differences [1 /{name}] >>"), Described("FontFile3"), GeneratedFonts.Compact(Names, false), "/Subtype /Type1C");

    private static byte[] DrawnSource(string removed, string name) => TwoPages($"BT /F1 5 Tf 10 20 Td ({removed}) Tj ET", "BT /F3 20 Tf 60 150 Td <01> Tj ET", PdfRedactionLetterShapeTests.Fonts,
        [
            $"<< /Type /Font /Subtype /Type3 /FontBBox [0 0 1000 1000] /FontMatrix [0.001 0 0 0.001 0 0] /Encoding << /Differences [1 /{name}] >> /FirstChar 1 /LastChar 1 /Widths [900] /CharProcs << /{name} 10 0 R >> {Letters} >>",
            NoFont, Raw("", "900 0 d0 100 100 500 500 re f"), NoFont, Map,
        ]);

    private static void AssertReported(byte[] source)
    {
        var result = Redacted(source);

        Assert.Contains(TextRemains, Codes(result));
        Assert.Equal(Pixels(source), Pixels(result.Pdf));
    }

    [Theory]
    [MemberData(nameof(Spellings))]
    public void The_name_of_a_glyph_kept_in_a_compact_font_is_reported_however_it_spells_the_removed_text(string name) => AssertReported(CompactSource(Secret, name));

    [Theory]
    [MemberData(nameof(Spellings))]
    public void The_names_of_a_TrueType_font_are_compared(string name)
    {
        AssertReported(TableSource(Secret, name));
        AssertReported(TableSource(Secret, name + "x", isCut: true));
    }

    [Theory]
    [MemberData(nameof(Spellings))]
    public void The_names_of_a_Type_1_font_are_compared(string name)
    {
        foreach (var packaging in new[] { "binary", "hex", "pfb" })
        {
            AssertReported(Type1Source(Secret, name, packaging));
        }
    }

    [Theory]
    [MemberData(nameof(Spellings))]
    public void The_names_an_encoding_gives_are_compared(string name) => AssertReported(DifferencesSource(Secret, name));

    // Nothing but the font looks for its drawings by name: the name goes, and there is nothing to report.
    [Theory]
    [MemberData(nameof(Spellings))]
    public void A_drawing_named_after_the_removed_text_loses_its_name(string name)
    {
        var source = DrawnSource(Secret, name);

        var result = Redacted(source);

        var store = PdfDocument.Open(result.Pdf).Store;
        var font = store.ObjectNumbers.Select(n => store.Resolve(new PdfReference(n, 0))).OfType<PdfDictionary>().Single(d => store.Get(d, "Subtype") is PdfName { Value: "Type3" });
        Assert.Equal(["g1"], store.Get<PdfDictionary>(font, "CharProcs")!.Entries.Select(e => e.Key));
        Assert.Equal("g1", ((PdfName)store.Get<PdfArray>(store.Get<PdfDictionary>(font, "Encoding"), "Differences")![1]).Value);
        Assert.Contains(Pixels(source), b => b < 128);
        Assert.Equal(Pixels(source), Pixels(result.Pdf));
        Assert.DoesNotContain(TextRemains, Codes(result));
    }

    // Bytes that are UTF-8, and a name in parts that are names of letters too.
    [Theory]
    [InlineData("Pierre", "pi_erre")]
    [InlineData("Seventeen", "seven_teen")]
    [InlineData("48213", "four_eight_two_one_three")]
    [InlineData("48213", "fouroldstyle_eightoldstyle_twooldstyle_onesuperior_threeinferior")]
    [InlineData("H\\351l\\350ne", "H_eacute_l_egrave_n_e")]
    [InlineData("H\\351l\\350ne", "uni0048006500300031_H_e_acutecomb")]
    [InlineData("Office", "O_f_f_i_c_e")]
    [InlineData("Office", "O_ffi_c_e.liga")]
    [InlineData("12-34-56", "12-34-56")]
    public void Other_words_are_read_from_the_names_too(string removed, string name)
    {
        var isAnother = name.EndsWith("acutecomb", StringComparison.Ordinal);

        Assert.Equal(!isAnother, Codes(Redacted(CompactSource(removed, name))).Contains(TextRemains));
        Assert.Equal(!isAnother, Codes(Redacted(TableSource(removed, name))).Contains(TextRemains));
    }

    [Fact]
    public void A_name_written_in_UTF_8_is_read()
    {
        // The name of the glyph has the length of its bytes.
        var font = GeneratedFonts.Compact(With("Hxxlxxne"), false);
        "H\u00e9l\u00e8ne"u8.CopyTo(font.AsSpan(font.AsSpan().IndexOf("Hxxlxxne"u8)));

        var result = Redacted(Source("H\\351l\\350ne", Type0("/UniJIS-UTF16-H"), Descendant("CIDFontType0", "FontFile3", "/DW 500"), font, "/Subtype /CIDFontType0C", "0008"));

        Assert.Contains(TextRemains, Codes(result));
    }

    // What fonts call their letters, signs and other drawings of them, against words that are part of those names.
    [Theory]
    [InlineData("A")]
    [InlineData("seven")]
    [InlineData("minute")]
    [InlineData("second")]
    [InlineData("a.sc")]
    [InlineData("s.alt")]
    [InlineData("parenleft.case")]
    [InlineData("seven.oldstyle")]
    [InlineData("uni0041.ss20")]
    [InlineData("u0041")]
    [InlineData("uni00410301")]
    [InlineData("Eacute")]
    [InlineData("Msmall")]
    [InlineData("i.loclTRK")]
    [InlineData("hyphen_hyphen.liga")]
    [InlineData("f_f_i")]
    public void The_names_of_letters_are_not_taken_for_the_removed_words(string name)
    {
        const string Removed = "Seven minutes, one minute and a second, CASE ASC SC 20 -- small oldstyle acute";

        foreach (var source in new[] { CompactSource(Removed, name), TableSource(Removed, name), Type1Source(Removed, name), DifferencesSource(Removed, name) })
        {
            var codes = Codes(Redacted(source));
            Assert.DoesNotContain(TextRemains, codes);
            Assert.DoesNotContain(Similar, codes);
        }
    }

    [Fact]
    public void A_Type_1_font_whose_glyphs_cannot_be_listed_is_reported()
    {
        static PdfRedactionResult Result(byte[] program) => Redacted(Source(Secret, Simple("Type1", "/Encoding << /Differences [1 /A] >>"), Described("FontFile"), program, ""));

        Assert.Contains("RedactUnreadableContentKept", Codes(Result("%!PS-AdobeFont-1.0: Test\n/FontName /Test def\ncurrentfile eexec\nnothing to read here"u8.ToArray())));
        Assert.DoesNotContain("RedactUnreadableContentKept", Codes(Result(FontPrograms.Type1().Program)));
    }
}
