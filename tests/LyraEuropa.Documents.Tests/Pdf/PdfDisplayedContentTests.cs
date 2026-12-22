// SPDX-License-Identifier: EUPL-1.2
using System.Buffers.Binary;
using System.Text;
using LyraEuropa.Documents.Imaging;
using LyraEuropa.Documents.Pdf;
using LyraEuropa.Documents.Pdf.Editing;
using LyraEuropa.Documents.Pdf.Objects;
using LyraEuropa.Documents.Pdf.Rendering;
using LyraEuropa.Documents.Pdf.Text;
using static LyraEuropa.Documents.Tests.Pdf.RedactionPdf;

namespace LyraEuropa.Documents.Tests.Pdf;

/// <summary>A redaction that writes only what the pages display (the default): the secret is in no part of the new file,
/// each kind of content left out is named in the gaps, and the pages look the same outside the areas.</summary>
public sealed class PdfDisplayedContentTests
{
    private const string OtherText = "TOPSECRET in a form nothing would recognise";
    private const string FontTwo = "<< /Font << /F1 7 0 R /F3 8 0 R >> >>";
    private const string Square = "0 0 1 rg 20 100 30 30 re f\n";

    private static PdfRedactionResult Displayed(byte[] source, PdfRectangle? area = null) => PdfRedactor.Redact(PdfDocument.Open(source), [new PdfRedaction(1, area ?? Area)]);

    private static byte[] Pixels(byte[] pdf, int page) =>
        PdfRenderer.Render(PdfDocument.Open(pdf).GetPage(page), new PdfRenderOptions { Dpi = 72 }, TestContext.Current.CancellationToken).Image.ConvertTo(ImageColorType.Rgba).Pixels;

    private static byte[] Bytes(params object[] parts) => [.. parts.SelectMany(p => p is byte[] bytes ? bytes : p is int value ? [(byte)value] : Encoding.Latin1.GetBytes((string)p))];

    private static byte[] Number(int value)
    {
        var bytes = new byte[4];
        BinaryPrimitives.WriteInt32BigEndian(bytes, value);
        return bytes;
    }

    // Content beside the pages, the entries that lead to it, the objects from 8 on, and the code of what the reader loses.
    public static TheoryData<string, string, string, object[], string> Beside() => new()
    {
        { "", "", "/Outlines << /First 8 0 R /Last 8 0 R /Count 1 >>", ["<< /Title (TOPSECRET) /Dest [3 0 R /Fit] >>"], "RedactBookmarksRemoved" },
        { "", "", "/Metadata 8 0 R", [Raw("/Type /Metadata /Subtype /XML", "<x>TOPSECRET</x>")], "RedactInformationRemoved" },
        { "/Annots [8 0 R]", "", "", [Annotation("Text", Outside, "/Contents (VE9QU0VDUkVU) /T (TOPSECRET)")], "RedactNotesRemoved" },
        { "/Annots [8 0 R]", "", "", [Annotation("Link", Outside, "/A << /S /URI /URI (http://x/TOPSECRET) >>")], "RedactLinksRemoved" },
        { "/Annots [8 0 R]", "", "/AcroForm << /Fields [8 0 R] >>", [Annotation("Widget", Outside, "/FT /Tx /T (TOPSECRET) /V (TOPSECRET)")], "RedactFormFieldsRemoved" },
        { "/Annots [8 0 R]", "", "/AcroForm << /Fields [8 0 R] /SigFlags 3 >>", [Annotation("Widget", Outside, "/FT /Sig /T (s) /V << /Type /Sig /Name (TOPSECRET) /Contents <00> /ByteRange [0 1 2 3] >>")], "RedactSignaturesRemoved" },
        { "", "", "/Lang (fr) /StructTreeRoot << /Type /StructTreeRoot /K << /S /Figure /Alt (TOPSECRET) >> >>", [], "RedactAccessibilityRemoved" },
        { "", "/Span << /ActualText (TOPSECRET) >> BDC EMC", "", [], "RedactAccessibilityRemoved" },
        { "", "", "/Names << /EmbeddedFiles << /Names [(a) << /EF << /F 8 0 R >> >>] >> >>", [Raw("/Type /EmbeddedFile", "TOPSECRET")], "RedactAttachedFilesRemoved" },
        { "", "", "/Names << /Dests << /Names [(TOPSECRET) [3 0 R /Fit]] >> >>", [], "RedactPageNamesRemoved" },
        { "", "", "/PageLabels << /Nums [0 << /P (TOPSECRET) >>] >>", [], "RedactPageNamesRemoved" },
        { "", "", "/OpenAction << /S /JavaScript /JS (app.alert\\('TOPSECRET'\\)) >>", [], "RedactScriptsRemoved" },
        { "/PieceInfo << /App << /Private (TOPSECRET) >> >>", "", "", [], "RedactApplicationDataRemoved" },
        { "", "/OC /MC0 BDC EMC", "/OCProperties << /OCGs [8 0 R] /D << >> >>", ["<< /Type /OCG /Name (TOPSECRET) >>"], "RedactLayersRemoved" },
        { "", "BT 3 Tr /F1 9 Tf 100 100 Td (T0PSECRET) Tj ET", "", [], "RedactHiddenTextRemoved" },
        { "", "", "", ["<< /Note (TOPSECRET) >>"], "RedactUnusedContentRemoved" },
    };

    [Theory]
    [MemberData(nameof(Beside))]
    public void What_the_pages_do_not_display_leaves_and_is_named_in_the_gaps(string page, string content, string catalog, object[] extra, string code)
    {
        var source = TwoPages(Public + SecretText, Public + content, FontOnly, extra, page2: page, catalog: catalog);

        var result = Displayed(source);

        Assert.Contains(result.GapDetails, g => g.Code == code);
        foreach (var hidden in new[] { Secret, "T0PSECRET", "VE9QU0VDUkVU" })
        {
            Assert.Equal([], PdfLeakScan.Find(result.Pdf, hidden));
        }

        Assert.Equal(Pixels(source, 2), Pixels(result.Pdf, 2));
        var written = PdfDocument.Open(result.Pdf);
        Assert.Equal(["Pages", "Type"], written.Store.Catalog.Entries.Select(e => e.Key).Order());
        Assert.Equal((null, "LyraEuropa.Documents"), (written.Information.Title, written.Information.Producer));
    }

    // Drawings of the second page that hold more than they draw: resources, content, objects from 8 on.
    public static TheoryData<string, string, object[]> Descriptions()
    {
        const string image = "/Type /XObject /Subtype /Image /Width 8 /Height 8 /ColorSpace /DeviceGray /BitsPerComponent 8 ";
        const string draw = "q 40 0 0 40 20 100 cm /X1 Do Q";
        const string spot = "/C1 cs 0.5 sc 20 100 30 30 re f";
        var profile = Bytes(new byte[36], "acsp", new byte[88], Number(1), "desc", Number(144), Number(22), "desc", new byte[4], Number(10), OtherText[..10]);
        profile = [.. Number(profile.Length), .. profile[4..]];
        return new TheoryData<string, string, object[]>
        {
            { WithForm, draw, [Raw(image, new string('a', 64) + "TOPSECRET")] },
            { WithForm, draw, [RawPdf.Stream(image + "/Filter /FlateDecode", [.. Deflated(new string('a', 64)), .. Bytes("TOPSECRET")])] },
            { "<< /Font << /F1 7 0 R >> /XObject << /TOPSECRET 8 0 R >> >>", "/TOPSECRET Do", [Raw(FormHead, Square)] },
            { "<< /Font << /F1 7 0 R >> /ColorSpace << /C1 [/Separation /TOPSECRET /DeviceGray << /FunctionType 2 /Domain [0 1] /N 1 /C0 [1] /C1 [0] >>] >> >>", spot, [] },
            { "<< /Font << /F1 7 0 R >> /ColorSpace << /C1 [/Separation /Black /DeviceGray 8 0 R] >> >>", spot, [Raw("/FunctionType 4 /Domain [0 1] /Range [0 1]", "{ % TOPSECRET\n1 exch sub } TOPSECRET")] },
            { "<< /Font << /F1 7 0 R >> /ColorSpace << /C1 [/ICCBased 8 0 R] >> >>", spot, [RawPdf.Stream("/N 1 /Alternate /DeviceGray", profile)] },
            { Colours("[/CalRGB << /WhitePoint [0.95 1 1.09] /Note (TOPSECRET) >>]"), "/C1 cs 0.5 0.2 0.1 sc 20 100 30 30 re f", [] },
            { Colours("[/Lab << /WhitePoint [0.95 1 1.09] /Range [-90 90 -90 90] /Note (TOPSECRET) >>]"), "/C1 cs 50 20 10 sc 20 100 30 30 re f", [] },
            { Colours("[/Indexed /DeviceRGB 1 (\\000\\100\\200\\300\\020\\040TOPSECRET)]"), "/C1 cs 1 sc 20 100 30 30 re f", [] },
            { Colours("[/Indexed [/ICCBased 9 0 R] 1 8 0 R]"), "/C1 cs 1 sc 20 100 30 30 re f", [Raw("", "abcdefTOPSECRET"), RawPdf.Stream("/N 3 /Alternate /DeviceRGB", Bytes(new byte[36], "acsp", new byte[92], "TOPSECRET"))] },
            { Colours("[/Indexed [/DeviceN [/Cyan /TOPSECRET] /DeviceRGB 8 0 R] 1 (abcd)]"), "/C1 cs 1 sc 20 100 30 30 re f", [Raw("/FunctionType 4 /Domain [0 1 0 1] /Range [0 1 0 1 0 1]", "{ 0.5 }")] },
            { Colours("[/DeviceRGB (TOPSECRET)]"), "/C1 cs 0 1 0 sc 20 100 30 30 re f", [] },
            { Colours("[/Pattern /DeviceRGB] /C2 [/TOPSECRET]"), "/C1 cs 1 0 0 sc 20 100 30 30 re f /C2 cs 0 0 1 rg 60 100 9 9 re f", [] },
            { Colours("/DeviceRGB"), "[3 2] 0 d /TOPSECRET ri /Perceptual ri 20 100 30 30 re S /TOPSECRET gs /TOPSECRET sh (TOPSECRET) d", [] },
            { WithForm, draw, [Raw("/Type /XObject /Subtype /Image /Width 8 /Height 1 /ImageMask true /Filter /CCITTFaxDecode /DecodeParms << /K -1 /Columns 8 /Rows 1 /BlackIs1 true /Note (TOPSECRET) >>", "\u0080\0\u0080\0")] },
            { FontOnly, Square + "% TOPSECRET\nBX (TOPSECRET) xy EX 0 0 9 9 re (TOPSECRET) f", [] },
            { FontTwo, "BT /F3 12 Tf 20 100 Td (A) Tj ET", ["<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding << /Differences [90 /TOPSECRET] >> /ToUnicode 9 0 R >>", Raw("", "1 beginbfchar <5A> <0054004F0050005300450043005200450054> endbfchar")] },
            { FontTwo, "BT /F3 20 Tf 20 100 Td (a) Tj ET", [Type3("9 0 R").Replace("/CharProcs <<", "/CharProcs << /TOPSECRET 10 0 R", StringComparison.Ordinal), Raw("", "1000 0 0 0 500 500 d1 0 0 500 500 re f"), Raw("", GlyphOfText)] },
        };
    }

    [Theory]
    [MemberData(nameof(Descriptions))]
    public void A_drawing_keeps_what_it_draws_and_loses_what_describes_it(string resources, string content, object[] extra)
    {
        var source = TwoPages(Public + SecretText, Public + content, resources, extra);

        var result = Displayed(source);

        AssertGone(source, result);
        Assert.Equal(Pixels(source, 2), Pixels(result.Pdf, 2));
    }

    private static string Colours(string spaces) => "<< /Font << /F1 7 0 R >> /ColorSpace << /C1 " + spaces + " >> >>";

    [Fact]
    public void The_symbols_pages_of_a_scan_share_lose_their_comments()
    {
        byte[] Part(int number, int type, int page, byte[] data) => Bytes(Number(number), type, 0, page, Number(data.Length), data);
        var kept = Part(0, 53, 0, Bytes(new byte[8]));
        var source = TwoPages(Public + SecretText, Public + DrawImage, WithForm,
        [
            RawPdf.Stream("/Type /XObject /Subtype /Image /Width 8 /Height 8 /ColorSpace /DeviceGray /BitsPerComponent 1 /Filter /JBIG2Decode /DecodeParms << /JBIG2Globals 9 0 R /Note (TOPSECRET) >>", Part(2, 48, 1, new byte[19])),
            RawPdf.Stream("", Bytes(kept, Part(1, 62, 0, Bytes("\u0020\0\0\0TOPSECRET\0\0")))),
        ]);

        var result = Displayed(source);

        AssertGone(source, result);
        var store = PdfDocument.Open(result.Pdf).Store;
        var image = store.ObjectNumbers.Select(n => store.Resolve(new PdfReference(n, 0))).OfType<PdfStream>().Single(s => store.Get(s, "Subtype") is PdfName { Value: "Image" });
        Assert.Equal(kept, store.Get<PdfStream>(store.Get<PdfDictionary>(image, "DecodeParms"), "JBIG2Globals") is { } globals ? store.DecodeBytes(globals) : null);
    }

    [Theory]
    [InlineData("9 0 R", "Codes")]
    [InlineData("/UniGB-UCS2-H", "UniGB-UCS2-H")]
    [InlineData("/TOPSECRET-H", "Identity-H")]
    public void The_character_map_of_a_font_keeps_the_codes_shown_and_no_word(string encoding, string expected)
    {
        var source = TwoPages(Public + SecretText, Public + "BT /F3 12 Tf 20 100 Td <00410042> Tj ET", FontTwo,
        [
            $"<< /Type /Font /Subtype /Type0 /BaseFont /Arial /Encoding {encoding} /ToUnicode 10 0 R /DescendantFonts [<< /Type /Font /Subtype /CIDFontType2 /BaseFont /Arial /CIDSystemInfo << /Registry (Adobe) /Ordering (TOPSECRET) /Supplement 0 >> /DW 600 >>] >>",
            Raw("/Type /CMap /CMapName /TOPSECRET", "% TOPSECRET\nbegincmap 1 begincodespacerange <0000> <FFFF> endcodespacerange 1 begincidrange <0000> <00FF> 5 endcidrange endcmap"),
            Raw("", "1 begincodespacerange <0000> <FFFF> endcodespacerange 1 beginbfrange <0041> <0042> <0041> endbfrange"),
        ]);

        var result = Displayed(source);

        AssertGone(source, result);
        var page = PdfDocument.Open(result.Pdf).GetPage(2);
        Assert.EndsWith("AB", string.Concat(page.Letters.Select(l => l.Value)), StringComparison.Ordinal);
        Assert.Equal(PdfDocument.Open(source).GetPage(2).Letters.Select(l => Math.Round(l.X, 2)), page.Letters.Select(l => Math.Round(l.X, 2)));
        var everything = string.Join('\n', PdfDocument.Open(result.Pdf).Store.ObjectNumbers.Select(n => PdfDocument.Open(result.Pdf).Store.Resolve(new PdfReference(n, 0))).OfType<PdfDictionary>().Select(d => (d["Encoding"] as PdfName)?.Value ?? (d["CMapName"] as PdfName)?.Value));
        Assert.Contains(expected, everything, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("1 (a \\) (b) c) 2", "1 () 2")]
    [InlineData("(Adobe) (Adobf)", "(Adobe) ()")]
    [InlineData("1 % (note\r2 (cut", "1 \n\r2 ()")]
    [InlineData("1 % note", "1 \n")]
    public void A_program_loses_its_comments_and_the_strings_that_name_nothing(string program, string expected) =>
        Assert.Equal(expected, Encoding.Latin1.GetString(DisplayedPrograms.WithoutComments(Encoding.Latin1.GetBytes(program))));

    [Theory]
    [InlineData("")]
    [InlineData("nothing")]
    [InlineData("\u00FF\u00D8nothing")]
    [InlineData("\u00FF\u00D8\u00FF\u00FE\0")]
    [InlineData("\u00FF\u00D8\u00FF\u00FE\0\u0040cut")]
    [InlineData("\u00FF\u0040\u00FF\u0051\0\u0040cut")]
    public void A_damaged_picture_is_not_said_to_be_cleaned(string data)
    {
        Assert.Null(DisplayedPictures.Jpeg(Encoding.Latin1.GetBytes(data), Stream.Null));
    }

    [Theory]
    [InlineData("/ColorSpace << /C1 [/ICCBased 8 0 R] >>", "/C1 cs 0.5 0.2 0.1 sc 20 100 30 30 re f", "/N 3 /Alternate /DeviceRGB")]
    [InlineData("/XObject << /X1 8 0 R >>", "/X1 Do", "/Type /XObject /Subtype /Image /Width 8 /Height 8 /ColorSpace /DeviceGray /BitsPerComponent 8 /Filter /DCTDecode")]
    [InlineData("/XObject << /X1 8 0 R >>", "/X1 Do", "/Type /XObject /Subtype /Image /Width 8 /Height 8 /ColorSpace /DeviceGray /BitsPerComponent 8 /Filter /JPXDecode")]
    [InlineData("/XObject << /X1 8 0 R >>", "/X1 Do", "/Type /XObject /Subtype /Image /Width 8 /Height 8 /ColorSpace /DeviceGray /BitsPerComponent 8 /Filter /FlateDecode")]
    [InlineData("/Font << /F1 7 0 R /F3 << /Type /Font /Subtype /TrueType /BaseFont /Arial /FontDescriptor << /Type /FontDescriptor /FontName /Arial /Flags 32 /FontFile2 8 0 R >> >> >>", "BT /F3 9 Tf (a) Tj ET", "")]
    [InlineData("/Font << /F1 7 0 R /F3 << /Type /Font /Subtype /Type1 /BaseFont /Arial /FontDescriptor << /Type /FontDescriptor /FontName /Arial /Flags 32 /FontFile3 8 0 R >> >> >>", "BT /F3 9 Tf (a) Tj ET", "/Subtype /Type1C")]
    public void Displayed_data_nobody_understands_is_never_kept_in_silence(string resources, string content, string entries)
    {
        var source = TwoPages(Public + SecretText, Public + content, $"<< {(resources.Contains("/F1", StringComparison.Ordinal) ? string.Empty : "/Font << /F1 7 0 R >>")} {resources} >>", [Raw(entries, "damaged TOPSECRET data")]);

        var result = Displayed(source);

        Assert.Contains(result.GapDetails, g => g.Code == "RedactUnreadableContentKept");
    }

    private static byte[] Segment(byte marker, string data) => Bytes(0xFF, (int)marker, 0, data.Length + 2, data);

    private static byte[] Box(string type, byte[] data) => Bytes(Number(data.Length + 8), type, data);

    // Pictures whose format has room for a text: the filter, the bytes, and the bytes that have to stay.
    public static TheoryData<string, byte[], byte[]> Pictures()
    {
        var pixels = Bytes(Segment(0xC0, "\b\0\b\0\b\u0001\u0001\u0011\0"), Segment(0xDA, "\u0001\u0001\0\0?\0"), 0x12, 0xFF, 0x00, 0x34);
        var (start, end) = (Bytes(0xFF, 0xD8), Bytes(0xFF, 0xD9));
        var codestream = Bytes(Segment(0x51, new string('\0', 40)));
        byte[] Tile(byte[] header) => Bytes(0xFF, 0x90, 0, 10, 0, 0, Number(12 + header.Length + 6), 0, 1, header, 0xFF, 0x93, "abcd", 0xFF, 0xD9);
        var comment = Segment(0x64, "\0\u0001TOPSECRET");
        var boxes = Bytes(Box("jP  ", Bytes("\r\n\u0087\n")), Box("ftyp", Bytes("jp2 \0\0\0\0jp2 ")), Box("jp2h", Box("ihdr", new byte[14])));
        byte[] Part(int number, int type, string data) => Bytes(Number(number), type, 0, 1, Number(data.Length), data);
        var (page, last) = (Part(0, 48, new string('\0', 19)), Part(2, 49, ""));
        return new TheoryData<string, byte[], byte[]>
        {
            { "DCTDecode", Bytes(start, Segment(0xFE, "TOPSECRET"), pixels, end), Bytes(start, pixels, end) },
            { "DCTDecode", Bytes(start, Segment(0xE1, "Exif\0\0TOPSECRET"), Segment(0xEE, "Adobe\0d\0\0\0\0\u0001TOPSECRET"), pixels, end, "TOPSECRET"), Bytes(start, Segment(0xEE, "Adobe\0d\0\0\0\0\u0001"), pixels, end) },
            { "DCTDecode", Bytes(start, Segment(0xE0, "JFIF\0\u0001\u0001\0\0\u0001\0\u0001\u0003\u0001TOPSECRET"), pixels, end), Bytes(start, Segment(0xE0, "JFIF\0\u0001\u0001\0\0\u0001\0\u0001\0\0"), pixels, end) },
            { "DCTDecode", Bytes(start, 0xFF, Segment(0xFE, "TOPSECRET"), pixels), Bytes(start, pixels) },
            { "JPXDecode", Bytes(0xFF, 0x4F, codestream, comment, Tile(comment)), Bytes(0xFF, 0x4F, codestream, Tile([])) },
            { "JPXDecode", Bytes(boxes, Box("xml ", Bytes("<a>TOPSECRET</a>")), Box("jp2c", Bytes(0xFF, 0x4F, codestream, Tile([])))), Bytes(boxes, Box("jp2c", Bytes(0xFF, 0x4F, codestream, Tile([])))) },
            { "JBIG2Decode", Bytes(page, Part(1, 62, "\u0020\0\0\0TOPSECRET\0\0"), last), Bytes(page, last) },
        };
    }

    [Theory]
    [MemberData(nameof(Pictures))]
    public void A_picture_keeps_its_pixels_and_loses_its_comments(string filter, byte[] data, byte[] expected)
    {
        var picture = RawPdf.Stream("/Type /XObject /Subtype /Image /Width 8 /Height 8 /ColorSpace /DeviceGray /BitsPerComponent 8 /Filter /" + filter, data);
        var source = TwoPages(Public + SecretText, Public + DrawImage, WithForm, [picture]);

        var displayed = Displayed(source);
        var compared = PdfRedactor.Redact(PdfDocument.Open(source), [new PdfRedaction(1, Area)], Comparing);

        AssertGone(source, displayed);
        Assert.Contains(displayed.GapDetails, g => g.Code == "RedactImageMetadataRemoved");
        var store = PdfDocument.Open(displayed.Pdf).Store;
        Assert.Contains(store.ObjectNumbers.Select(n => store.Resolve(new PdfReference(n, 0))).OfType<PdfStream>(), s => s.Data.AsSpan().SequenceEqual(expected));
        Assert.Contains(compared.GapDetails, g => g.Code == TextRemains);
    }

    // The four operators that show a text; the last one also sets the spaces between words and letters.
    [Theory]
    [InlineData("2 1 (A b) \" (C d) Tj", false)]
    [InlineData("(A b) ' [(C) -50 (d) 20] TJ (e) Tj", false)]
    [InlineData("3 Tr 2 1 (TOPSECRET x) \" 0 Tr (C d) Tj", true)]
    [InlineData("3 Tr (TOPSECRET x) ' [(TOP) -50 (SECRET)] TJ 0 Tr (C d) Tj", true)]
    public void A_text_keeps_its_place_whatever_operator_shows_it(string shows, bool hasUnseen)
    {
        var source = TwoPages("BT /F1 12 Tf 10 20 Td (Other) Tj ET", Public + "BT /F1 12 Tf 14 TL 10 120 Td " + shows + " ET", FontOnly, []);

        var result = Displayed(source);

        (string, double, double)[] Letters(byte[] pdf) => [.. PdfDocument.Open(pdf).GetPage(2).Letters.Select(l => (l.Value, Math.Round(l.X, 2), Math.Round(l.Y, 2)))];
        var (before, after) = (Letters(source), Letters(result.Pdf));
        Assert.Equal(hasUnseen ? [.. before.Take(6), .. before.TakeLast(3)] : before, after);
        Assert.Equal(hasUnseen, result.GapDetails.Any(g => g.Code == "RedactHiddenTextRemoved"));
        Assert.Equal([], PdfLeakScan.Find(result.Pdf, Secret));
    }

    [Theory]
    [InlineData("(Alpha) \"")]
    [InlineData("1 (Alpha) \"")]
    [InlineData("12 Tj")]
    public void An_operator_without_what_it_needs_shows_nothing(string shows)
    {
        var result = Displayed(TwoPages("BT /F1 12 Tf 10 20 Td (Other) Tj ET", Public + "BT /F1 12 Tf 10 120 Td " + shows + " ET", FontOnly, []));

        Assert.Equal("Public", PdfDocument.Open(result.Pdf).GetPage(2).Text.Trim());
    }

    // Without a colour space nobody can compute how long the pixels are: the format of the picture tells it instead.
    [Theory]
    [MemberData(nameof(Pictures))]
    public void A_picture_without_a_colour_space_still_says_where_it_ends(string filter, byte[] data, byte[] expected)
    {
        var picture = RawPdf.Stream("/Type /XObject /Subtype /Image /Width 8 /Height 8 /Filter /" + filter, data);

        var result = Displayed(TwoPages(Public + SecretText, Public + DrawImage, WithForm, [picture]));

        var store = PdfDocument.Open(result.Pdf).Store;
        Assert.Contains(store.ObjectNumbers.Select(n => store.Resolve(new PdfReference(n, 0))).OfType<PdfStream>(), s => s.Data.AsSpan().SequenceEqual(expected));

        // One of the JPEG pictures has no end mark, which is what is said of it.
        Assert.Equal(filter == "DCTDecode" && expected is not [.., 0xFF, 0xD9], result.GapDetails.Any(g => g.Code == "RedactUnreadableContentKept"));
    }

    [Theory]
    [InlineData("/F /DCT", "\u00FF\u00D8\u00FF\u00C0\0\u000B\b\0\b\0\b\u0001\u0001\u0011\0\u00FF\u00DA\0\b\u0001\u0001\0\0?\0\u0012\u0034\u00FF\u00D9", true)]
    [InlineData("/F /CCF /DP << /K -1 /Columns 8 >>", "\u0026\u00A0\u0010\u0001", true)]
    [InlineData("/F /CCITTFaxDecode /DP << /K -1 /Columns 8 >>", "\u0026\u00A0\u0010\u0001", true)]
    [InlineData("/F /AHx", "6162636465666768>", false)]
    public void An_inline_picture_of_unknown_colours_is_doubtful_unless_its_format_says_where_it_ends(string filter, string data, bool saysWhere)
    {
        var content = "q 40 0 0 40 20 100 cm BI /W 8 /H 8 /BPC 8 /CS /Nope " + filter + " ID " + data + " EI Q";

        var result = Displayed(TwoPages(Public + SecretText, Public + content, FontOnly, []));

        Assert.Equal(!saysWhere, result.GapDetails.Any(g => g.Code == "RedactUnreadableContentKept"));
        Assert.True(!saysWhere || Encoding.Latin1.GetString(PdfDocument.Open(result.Pdf).GetPage(2).ContentBytes()).Contains(data, StringComparison.Ordinal));
    }

    [Fact]
    public void A_seen_note_becomes_part_of_the_page_and_looks_the_same()
    {
        var source = TwoPages(Public + SecretText, Public, FontOnly,
            [Annotation("Stamp", "100 100 160 120", "/F 4 /Contents (TOPSECRET) /AP << /N 9 0 R >>"), Raw("/Type /XObject /Subtype /Form /BBox [0 0 30 10] /Matrix [2 0 0 2 5 5] " + OwnFont, "0.9 0.9 0.2 rg 0 0 30 10 re f 0 g BT /F1 8 Tf 2 2 Td (seen) Tj ET")],
            page2: "/Annots [8 0 R]");

        var result = Displayed(source);

        AssertGone(source, result);
        Assert.Contains(result.GapDetails, g => g.Code == "RedactNotesRemoved");
        Assert.Null(PdfDocument.Open(result.Pdf).GetPage(2).Dictionary["Annots"]);
        Assert.Contains("seen", PdfDocument.Open(result.Pdf).GetPage(2).Text, StringComparison.Ordinal);
        Assert.Equal(Pixels(source, 2), Pixels(result.Pdf, 2));
    }

    [Theory]
    [InlineData("/OFF [8 0 R]", "8 0 R", false)]
    [InlineData("/BaseState /OFF", "8 0 R", false)]
    [InlineData("/BaseState /OFF /ON [8 0 R]", "8 0 R", true)]
    [InlineData("/OFF [8 0 R]", "<< /Type /OCMD /OCGs [8 0 R 9 0 R] >>", true)]
    [InlineData("/OFF [8 0 R]", "<< /Type /OCMD /OCGs [8 0 R 9 0 R] /P /AllOn >>", false)]
    [InlineData("/OFF [8 0 R]", "<< /Type /OCMD /OCGs [8 0 R 9 0 R] /P /AnyOff >>", true)]
    [InlineData("/OFF [8 0 R]", "<< /Type /OCMD /OCGs [8 0 R 9 0 R] /P /AllOff >>", false)]
    [InlineData("/OFF [8 0 R]", "<< /Type /OCMD /VE [/Not 8 0 R] >>", true)]
    [InlineData("/OFF [8 0 R]", "<< /Type /OCMD /VE [/And 8 0 R [/Not 9 0 R]] >>", false)]
    [InlineData("/OFF [8 0 R]", "<< /Type /OCMD /VE [/Or 8 0 R 9 0 R] >>", true)]
    public void A_layer_is_drawn_for_good_or_left_out_as_the_document_opens(string configuration, string layer, bool isShown)
    {
        var source = TwoPages(Public + SecretText, "BT /F1 12 Tf 10 100 Td /OC /M1 BDC (Layer) Tj EMC (after) Tj ET /OC /M1 BDC " + Square + "EMC", "<< /Font << /F1 7 0 R >> /Properties << /M1 " + layer + " >> >>",
            ["<< /Type /OCG /Name (a) >>", "<< /Type /OCG /Name (b) >>"], catalog: "/OCProperties << /OCGs [8 0 R 9 0 R] /D << " + configuration + " >> >>");

        var result = Displayed(source);

        var (before, after) = (PdfDocument.Open(source).GetPage(2), PdfDocument.Open(result.Pdf).GetPage(2));
        Assert.Equal(isShown ? "Layerafter" : "after", string.Concat(after.Letters.Select(l => l.Value)));
        Assert.Equal(before.Letters[5].X, after.Letters[^5].X, 3);
        Assert.Equal(isShown, Pixels(source, 2).AsSpan().SequenceEqual(Pixels(result.Pdf, 2)));
    }

    [Fact]
    public void Words_an_area_removed_that_another_page_still_shows_are_reported()
    {
        var result = Displayed(TwoPages(Public + SecretText, Public + "BT /F1 12 Tf 10 100 Td (TOP) Tj (SECRET) Tj ET", FontOnly, []));

        Assert.Contains(result.GapDetails, g => g.Code == TextRemains && g.Message.Contains("(page(s) 2)", StringComparison.Ordinal));
        Assert.DoesNotContain(Displayed(TwoPages(Public + SecretText, Public, FontOnly, [])).GapDetails, g => g.Code == TextRemains);
    }

    [Fact]
    public void Small_numbers_keep_their_digits()
    {
        var source = TwoPages(Public + SecretText, "q 0.00002 0 0 0.00002 20 100 cm 0 0 2000000 1500000 re f Q", FontOnly, []);

        Assert.Equal(Pixels(source, 2), Pixels(Displayed(source).Pdf, 2));
    }

    [Fact]
    public void A_line_outside_the_areas_is_not_said_to_be_covered()
    {
        Assert.DoesNotContain(Displayed(TwoPages(Square + SecretText, Public, FontOnly, [])).GapDetails, g => g.Code == "RedactVectorsPaintedOver");
        Assert.Contains(Displayed(TwoPages("0 10 50 20 re f " + SecretText, Public, FontOnly, [])).GapDetails, g => g.Code == "RedactVectorsPaintedOver");
    }
}
