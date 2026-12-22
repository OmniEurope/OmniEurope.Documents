// SPDX-License-Identifier: EUPL-1.2
using System.Text;
using System.Text.RegularExpressions;
using LyraEuropa.Documents.Pdf;
using LyraEuropa.Documents.Pdf.Editing;
using LyraEuropa.Documents.Pdf.Text;
using static LyraEuropa.Documents.Tests.Pdf.RedactionPdf;

namespace LyraEuropa.Documents.Tests.Pdf;

/// <summary>What the removed text, or the text asked for, may look like where it stays: drawn letter by letter, from the
/// end, in a column, typed without its accents, or shown with a font that does not say what its letters are.</summary>
public sealed class PdfRedactionSpellingTests
{
    private const string Similar = "RedactSimilarTextKept";
    private const string SimilarMetadata = "RedactSimilarMetadataKept";
    private const string Unreadable = "RedactTextUnreadable";
    private const string RemovedUnreadable = "RedactRemovedTextUnreadable";
    private const string Unchecked = "RedactUncheckedContent";
    private static readonly PdfRectangle LowerHalf = new(0, 0, 200, 140);

    private static string At(double x, double y, string text) => FormattableString.Invariant($"BT /F1 12 Tf {x} {y} Td ({text}) Tj ET\n");

    private static IEnumerable<string> Codes(PdfRedactionResult result) => result.GapDetails.Select(g => g.Code);

    // How the letters are drawn under the area, and what a note says elsewhere.
    public static TheoryData<string, string> Drawings()
    {
        static string Letters(string text, Func<int, (double X, double Y)> place, bool fromEnd = false)
        {
            var drawn = text.Select((c, i) => At(place(i).X, place(i).Y, c.ToString()));
            return string.Concat(fromEnd ? drawn.Reverse() : drawn);
        }

        return new TheoryData<string, string>
        {
            { Letters("ZORGLUBIX", i => (10 + (18 * i), 20)), "Dossier ZORGLUBIX" },
            { At(5, 20, "Nom") + Letters("DUPONT", i => (50 + (20 * i), 20)), "jean.dupont@exemple.be" },
            { Letters("ZORGLUBIX", i => (10 + (9 * i), 20), fromEnd: true), "Dossier ZORGLUBIX" },
            { Letters("ZORGLUBIX", i => (20, 130 - (14 * i))), "Dossier ZORGLUBIX" },
            { Letters("85073112345", i => (10 + (15 * i), 20)), "registre 85073112345" },
            { Letters("ZORGLUBIX", i => (10 + (9 * i), 20)) + Letters("ZORGLUBIX", i => (10.3 + (9 * i), 20)), "Dossier ZORGLUBIX" },
            { At(10, 20, "XIBULGROZ"), "Dossier ZORGLUBIX" },
            { At(10, 20, "+32 475 12 34 56"), "tel 0475123456" },
            { At(10, 20, "Paul Kahn"), "pkahn@exemple.be" },
            { At(10, 20, "HELENE"), "voir H\u00e9l\u00e8ne" },
            { At(10, 20, "STRASSER"), "voir Stra\u00dfer" },
        };
    }

    [Theory]
    [MemberData(nameof(Drawings))]
    public void Removed_letters_are_compared_in_the_order_they_are_read(string drawn, string note)
    {
        var source = TwoPages(Public + drawn, Public, FontOnly, [Annotation("Text", Outside, $"/Contents ({note})")], page2: "/Annots [8 0 R]");

        var result = PdfRedactor.Redact(PdfDocument.Open(source), [new PdfRedaction(1, LowerHalf)], Comparing);

        Assert.Contains(Codes(result), c => c is TextRemains or Similar);
    }

    [Theory]
    [InlineData("Le total de cette page avec les notes")]
    [InlineData("Paul est parti dans le nord")]
    public void Common_words_are_not_taken_for_the_removed_ones(string note)
    {
        var source = TwoPages(Public + At(10, 20, "Dans cette note avec Marc"), Public, FontOnly, [Annotation("Text", Outside, $"/Contents ({note.Replace("cette ", "", StringComparison.Ordinal).Replace("avec ", "", StringComparison.Ordinal).Replace("dans ", "", StringComparison.Ordinal)})")], page2: "/Annots [8 0 R]");

        Assert.DoesNotContain(Codes(PdfRedactor.Redact(PdfDocument.Open(source), [new PdfRedaction(1, Area)], Comparing)), c => c is TextRemains or Similar);
    }

    // What the second page shows, and the text asked for: it is not redacted there, so it has to be reported.
    [Theory]
    [InlineData("B o b", "Bob", false)]
    [InlineData("Stra\u00dfer", "STRASSER", true)]
    [InlineData("H\u00e9l\u00e8ne", "Helene", false)]
    [InlineData("Helene", "H\u00e9l\u00e8ne", false)]
    [InlineData("Dupont", "DUPONT", false)]
    public void Another_spelling_of_the_text_asked_for_is_reported(string shown, string asked, bool ignoreCase)
    {
        var second = shown.Contains(' ', StringComparison.Ordinal) ? string.Concat(shown.Split(' ').Select((c, i) => At(20 + (18 * i), 100, c))) : At(20, 100, shown);
        foreach (var options in new[] { Comparing, new PdfRedactionOptions() })
        {
            var result = PdfRedactor.RedactText(PdfDocument.Open(TwoPages(Public, Public + second, FontOnly, [])), asked, ignoreCase, options);

            Assert.Contains(Codes(result), c => c is TextRemains or Similar);
        }
    }

    [Fact]
    public void A_pattern_cut_over_two_places_of_a_page_is_reported()
    {
        var source = TwoPages(Public, Public + At(10, 100, "ZORG") + At(150, 100, "LUBIX"), FontOnly, []);

        Assert.Contains(Similar, Codes(PdfRedactor.RedactText(PdfDocument.Open(source), new Regex("ZORG ?LUBIX", RegexOptions.None, TimeSpan.FromSeconds(5)))));
    }

    private const string Codes1To9 = "BT /F3 12 Tf 10 20 Td <010203040506070809> Tj ET\n";

    private static string Mapped(params string[] texts) =>
        "1 begincodespacerange <00> <FF> endcodespacerange " + texts.Length + " beginbfchar " + string.Concat(texts.Select((t, i) => $"<{i + 1:X2}> <{Convert.ToHexString(Encoding.BigEndianUnicode.GetBytes(t))}> ")) + "endbfchar";

    // Fonts that draw letters and do not say which: the entries of the font, then its other objects from 10 on.
    public static TheoryData<string, object[]> SilentFonts() => new()
    {
        { "/Encoding << /Differences [1 /g1 /g2 /g3 /g4 /g5 /g6 /g7 /g8 /g9] >>", [] },
        { "/Encoding << /Differences [1 /za /ob /rc /gd /le /uf /bg /ih /xi] >>", [] },
        { "/ToUnicode 10 0 R", [Raw("", Mapped("\uF05A", "\uF04F", "\uF052", "\uF047", "\uF04C", "\uF055", "\uF042", "\uF049", "\uF058"))] },
        { "/ToUnicode 10 0 R", [Raw("", Mapped(" ", " ", " ", " ", " ", " ", " ", " ", " "))] },
        { "/ToUnicode 10 0 R /FontDescriptor 11 0 R", [Raw("", Mapped("Z", "O", "R", "G")), "<< /Type /FontDescriptor /FontName /Foo /Flags 4 /FontFile3 12 0 R >>", RawPdf.Stream("/Subtype /Type1C", CompactFont(named: false))] },
        { "/FontDescriptor 10 0 R", ["<< /Type /FontDescriptor /FontName /Foo /Flags 4 /FontFile 11 0 R >>", Raw("/Length1 5000", "%!PS-AdobeFont-1.0: Foo\n/Encoding 256 array\neexec")] },
        { "/FontDescriptor 10 0 R", ["<< /Type /FontDescriptor /FontName /Foo /Flags 4 /FontFile3 11 0 R >>", Raw("/Subtype /Type1C", "damaged")] },
    };

    private static byte[] WithFont(string entries, object[] extra, string first, string second) => TwoPages(Public + first, Public + second, "<< /Font << /F1 7 0 R /F3 8 0 R >> >>",
        [$"<< /Type /Font /Subtype /Type1 /BaseFont /Foo /FirstChar 1 /LastChar 9 /Widths [700 700 700 700 700 700 700 700 700] {entries} >>", "null", .. extra]);

    [Theory]
    [MemberData(nameof(SilentFonts))]
    public void Letters_no_font_identifies_are_reported(string entries, object[] extra)
    {
        var removed = PdfRedactor.Redact(PdfDocument.Open(WithFont(entries, extra, Codes1To9, string.Empty)), [new PdfRedaction(1, Area)], Comparing);
        Assert.Contains(RemovedUnreadable, Codes(removed));
        foreach (var options in new[] { Comparing, new PdfRedactionOptions() })
        {
            Assert.Contains(Unreadable, Codes(PdfRedactor.RedactText(PdfDocument.Open(WithFont(entries, extra, string.Empty, Codes1To9)), "ZORGLUBIX", options: options)));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Letters_are_read_from_the_encoding_a_compact_font_carries(bool isWrapped)
    {
        var program = CompactFont(named: true);
        if (isWrapped)
        {
            program = [.. "OTTO"u8, 0, 1, 0, 16, 0, 0, 0, 0, .. "CFF "u8, 0, 0, 0, 0, 0, 0, 0, 28, 0, 0, (byte)(program.Length >> 8), (byte)program.Length, .. program];
        }

        var source = WithFont("/FontDescriptor 10 0 R", ["<< /Type /FontDescriptor /FontName /Foo /Flags 4 /FontFile3 11 0 R >>", RawPdf.Stream("/Subtype /" + (isWrapped ? "OpenType" : "Type1C"), program)], Codes1To9, string.Empty);

        Assert.Equal("ZORGLUBIX", string.Concat(PdfDocument.Open(source).GetPage(1).Letters.Select(l => l.Value).Skip(6)));
        var result = PdfRedactor.RedactText(PdfDocument.Open(source), "ZORGLUBIX");
        Assert.Equal("ZORGLUBIX", result.RemovedText);
        Assert.DoesNotContain(Unreadable, Codes(result));

        // The letters that left have no shape, name nor code in the font any more.
        Assert.Equal([], PdfLeakScan.Find(result.Pdf, "ABCDEF+Foo"));
    }

    // Nine squares on the codes 1 to 9: Z O R G L U B I X in the names of the format, or names that say nothing.
    private static byte[] CompactFont(bool named)
    {
        static byte[] Index(params byte[][] items) => items.Length == 0 ? [0, 0] :
            [0, (byte)items.Length, 2, .. Enumerable.Range(0, items.Length + 1).Select(i => 1 + items.Take(i).Sum(x => x.Length)).SelectMany(o => new[] { (byte)(o >> 8), (byte)o }), .. items.SelectMany(i => i)];
        static byte[] Long(int value) => [29, (byte)(value >> 24), (byte)(value >> 16), (byte)(value >> 8), (byte)value];
        static byte[] Top(int charset, int encoding, int outlines) => [.. Long(charset), 15, .. Long(encoding), 16, .. Long(outlines), 17];

        int[] letters = [59, 48, 51, 40, 45, 54, 35, 42, 57];
        var strings = Index(named ? [] : [.. Enumerable.Range(1, 9).Select(i => Encoding.ASCII.GetBytes("c" + i))]);
        byte[] charset = [0, .. letters.SelectMany((sid, i) => named ? new byte[] { 0, (byte)sid } : [(byte)((391 + i) >> 8), (byte)(391 + i)])];
        byte[] encoding = [0, 9, 1, 2, 3, 4, 5, 6, 7, 8, 9];
        byte[] head = [1, 0, 4, 2, .. Index(Encoding.ASCII.GetBytes("ABCDEF+Foo"))];
        var start = head.Length + Index(Top(0, 0, 0)).Length + strings.Length + 2;
        return [.. head, .. Index(Top(start, start + charset.Length, start + charset.Length + encoding.Length)), .. strings, 0, 0, .. charset, .. encoding,
            .. Index([[14], .. Enumerable.Repeat(new byte[] { 139, 139, 21, 189, 6, 189, 7, 14 }, 9)])];
    }

    [Fact]
    public void Letters_a_font_gives_no_height_are_still_under_the_area()
    {
        const string flat = "<< /Type /Font /Subtype /TrueType /BaseFont /Foo /Encoding /WinAnsiEncoding /FirstChar 65 /LastChar 90 /Widths [700] /FontDescriptor << /Type /FontDescriptor /FontName /Foo /Flags 32 /Ascent 0 /Descent 0 >> >>";
        var source = TwoPages(Public + "BT /F3 12 Tf 20 20 Td (A) Tj ET", Public, "<< /Font << /F1 7 0 R /F3 8 0 R >> >>", [flat]);

        Assert.Equal("A", PdfRedactor.Redact(PdfDocument.Open(source), [new PdfRedaction(1, new PdfRectangle(0, 25, 100, 40))]).RemovedText);
    }

    [Fact]
    public void The_same_picture_stored_in_another_way_is_reported()
    {
        const string head = "/Type /XObject /Subtype /Image /Width 9 /Height 2 /ColorSpace /DeviceGray /BitsPerComponent 8 ";
        var source = TwoPages(Public + DrawImage, Public + "q 90 0 0 30 10 100 cm /X2 Do Q", "<< /Font << /F1 7 0 R >> /XObject << /X1 8 0 R /X2 9 0 R >> >>",
            [SecretImage(), RawPdf.Stream(head + "/Filter /FlateDecode", Deflated("TOPSECRETpublicrow"))]);

        Assert.Contains(StillDrawn, Codes(PdfRedactor.Redact(PdfDocument.Open(source), [new PdfRedaction(1, Area)])));
        Assert.Contains(StillDrawn, Codes(PdfRedactor.Redact(PdfDocument.Open(source), [new PdfRedaction(1, Area)], Comparing)));
    }

    // Places the comparing mode did not read: the entries of the second page, the resources and the objects from 8 on.
    [Theory]
    [InlineData("/Annots [8 0 R]", "", "/Subtype /Stamp /Name /TOPSECRET")]
    [InlineData("/Annots [8 0 R]", "", "/Subtype /Text /Contents <FEFF0054004F0050001B00660072001B005300450043005200450054>")]
    [InlineData("/Annots [8 0 R]", "", "/Subtype /Text /App << /Style (TOPSECRET) >>")]
    [InlineData("", "/ColorSpace << /C1 [/Separation /TOPSECRET /DeviceGray << /FunctionType 2 /Domain [0 1] /N 1 >>] >>", "")]
    public void The_names_a_document_chooses_are_compared(string page2, string resources, string note)
    {
        var source = TwoPages(Public + SecretText, Public + (resources.Length > 0 ? "/C1 cs 1 sc 20 100 9 9 re f" : string.Empty), $"<< /Font << /F1 7 0 R >> {resources} >>", [$"<< /Type /Annot /Rect [{Outside}] {note} >>"], page2: page2);

        Assert.Contains(TextRemains, Codes(PdfRedactor.Redact(PdfDocument.Open(source), [new PdfRedaction(1, Area)], Comparing)));
    }

    [Theory]
    [InlineData("<x><!-- TOPSECRET --></x>")]
    [InlineData("<x><?app TOPSECRET?></x>")]
    public void The_comments_of_a_metadata_packet_are_compared(string packet)
    {
        var source = TwoPages(Public + SecretText, Public, FontOnly, [Raw("/Type /Metadata /Subtype /XML", packet)], page2: "/Metadata 8 0 R");

        AssertGone(source, PdfRedactor.Redact(PdfDocument.Open(source), [new PdfRedaction(1, Area)], Comparing));
    }

    [Fact]
    public void Areas_found_on_a_page_read_in_part_are_reported()
    {
        // Each form draws the next one a hundred times: more letters than are read.
        static string Many(string name) => string.Concat(Enumerable.Repeat($"/{name} Do ", 100));
        static byte[] Form(string resources, string content) => RawPdf.Stream(FormHead + $"/Resources << {resources} >>", RawPdf.Ascii(content));
        var source = TwoPages(Public + Many("X1") + SecretText, Public, "<< /Font << /F1 7 0 R >> /XObject << /X1 8 0 R >> >>",
            [Form("/XObject << /X 9 0 R >>", Many("X")), Form("/XObject << /X 10 0 R >>", Many("X")), Form("/Font << /F1 7 0 R >>", "BT /F1 1 Tf 100 180 Td (abcde) Tj ET")]);
        var document = PdfDocument.Open(source);

        var areas = PdfRedactor.FindText(document, "Public");

        Assert.Contains(Unchecked, Codes(PdfRedactor.Redact(document, areas)));
        Assert.DoesNotContain(SimilarMetadata, Codes(PdfRedactor.Redact(document, areas)));
    }
}
