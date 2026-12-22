// SPDX-License-Identifier: EUPL-1.2
using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;
using LyraEuropa.Documents.Pdf;
using LyraEuropa.Documents.Pdf.Editing;
using LyraEuropa.Documents.Pdf.Text;
using static LyraEuropa.Documents.Tests.Pdf.RedactionPdf;

namespace LyraEuropa.Documents.Tests.Pdf;

/// <summary>What the redaction does not remove is never passed over in silence: each document keeps removed text, or
/// something that cannot be read, in a form of its own, and the gaps must say so.</summary>
public sealed class PdfRedactionReportTests
{
    private const string Similar = "RedactSimilarTextKept";
    private const string Unchecked = "RedactUncheckedContent";
    private const string RemovedUnread = "RedactRemovedTextUnreadable";
    private const string UnreadableKept = "RedactUnreadableContentKept";

    private static string Shown(string text) => $"BT /F1 12 Tf 10 20 Td ({text}) Tj ET";

    // A document that shows a text under the area of page 1 and has more objects on page 2, drawn, annotated or named.
    private static byte[] Elsewhere(string text, string annotation = "", string content = "", string resources = FontOnly, string page = "", object[]? extra = null) =>
        TwoPages(Shown(text), Public + content, resources, [Annotation("Link", Outside, annotation), .. extra ?? []], page2: "/Annots [8 0 R] " + page);

    private static byte[] Titled(byte[] source, string title) => source.Replacing("/Root 1 0 R", $"/Root 1 0 R /Info << /Title ({title}) >>");

    /// <summary>Documents that keep the text of the area on page 2: what is shown, the document, the gap it must have.</summary>
    private static readonly Dictionary<string, (string Text, Func<byte[]> Source, string Code)> Repeats = new(StringComparer.Ordinal)
    {
        ["link with percent escapes"] = ("Luc Zorglubix", () => Elsewhere("Luc Zorglubix", "/A << /S /URI /URI (https://example.org/?n=Luc%20Zorglubi%78) >>"), TextRemains),
        ["link with an accent in UTF-8"] = ("Hélène", () => Elsewhere("H\\351l\\350ne", "/A << /S /URI /URI (mailto:a@example.org?subject=H%C3%A9l%C3%A8ne) >>"), TextRemains),
        ["link with an accent in Latin-1"] = ("Hélène", () => Elsewhere("H\\351l\\350ne", "/A << /S /URI /URI (https://example.org/H%E9l%E8ne) >>"), TextRemains),
        ["link with plus signs"] = ("Al Bo", () => Elsewhere("Al Bo", "/A << /S /URI /URI (https://example.org/?n=Al+Bo) >>"), TextRemains),
        ["script with Unicode escapes"] = ("Hélène", () => Elsewhere("H\\351l\\350ne", "/A << /S /JavaScript /JS (app.alert\\('H\\\\u00e9l\\\\xE8ne'\\)) >>"), TextRemains),
        ["script with a code point escape"] = ("Hélène", () => Elsewhere("H\\351l\\350ne", "/A << /S /JavaScript /JS (app.alert\\('H\\\\u{e9}l\\\\350ne'\\)) >>"), TextRemains),
        ["script in UTF-8 without a mark"] = ("Hélène", () => Elsewhere("H\\351l\\350ne", "/A << /S /JavaScript /JS (// H\\303\\251l\\303\\250ne) >>"), TextRemains),
        ["script in little-endian UTF-16"] = (Secret, () => Elsewhere(Secret, "/A << /S /JavaScript /JS <FFFE54004F00500053004500430052004500540000> >>"), TextRemains),
        ["rich text cut by tags"] = (Secret, () => Elsewhere(Secret, "/RC (<body><p>TOP<b>SEC</b>R&#69;T</p></body>)"), TextRemains),
        ["rich text without the accents"] = ("Hélène", () => Elsewhere("H\\351l\\350ne", "/Contents (Helene)"), Similar),
        ["replacement text on the page"] = (Secret, () => Elsewhere(Secret, content: "/Span << /ActualText (TOPSECRET) >> BDC 1 100 9 9 re f EMC"), TextRemains),
        ["replacement text in an appearance"] = (Secret, () => Elsewhere(Secret, "/AP << /N 9 0 R >>", extra: [Raw(FormHead, "/Span << /Alt (TOPSECRET) >> BDC 1 1 9 9 re f EMC")]), TextRemains),
        ["replacement text in a form"] = (Secret, () => Elsewhere(Secret, content: "/X1 Do", resources: "<< /Font << /F1 7 0 R >> /XObject << /X1 9 0 R >> >>", extra: [Raw(FormHead, "/Span << /E <FEFF0054004F0050005300450043005200450054> >> BDC 1 100 9 9 re f EMC")]), TextRemains),
        ["replacement text in a pattern"] = (Secret, () => Elsewhere(Secret, content: "/Pattern cs /P1 scn 0 100 9 9 re f", resources: "<< /Font << /F1 7 0 R >> /Pattern << /P1 9 0 R >> >>", extra: [Raw(TilingHead, "/Span << /ActualText (TOPSECRET) >> BDC 1 1 9 9 re f EMC")]), TextRemains),
        ["replacement text in a glyph"] = (Secret, () => Elsewhere(Secret, content: "BT /T3 9 Tf 9 99 Td (a) Tj ET", resources: "<< /Font << /F1 7 0 R /T3 10 0 R >> >>", extra: [Raw("", "1000 0 0 0 1 1 d1 /Span << /ActualText (TOPSECRET) >> BDC 1 1 9 9 re f EMC"), Type3("9 0 R")]), TextRemains),
        ["replacement text in a soft mask"] = (Secret, () => Elsewhere(Secret, content: "/G1 gs", resources: "<< /Font << /F1 7 0 R >> /ExtGState << /G1 << /SMask << /S /Luminosity /G 9 0 R >> >> >> >>", extra: [Raw(FormHead + MaskGroup, "/Span << /ActualText (TOPSECRET) >> BDC 1 1 9 9 re f EMC")]), TextRemains),
        ["comment of a content"] = (Secret, () => Elsewhere(Secret, content: "0 g % TOPSECRET\n0 g"), TextRemains),
        ["comment at the end of a content"] = (Secret, () => Elsewhere(Secret, content: "% TOPSECRET"), TextRemains),
        ["operand no operator takes"] = (Secret, () => Elsewhere(Secret, content: "0 g (TOP\\(\\)SECRET \\(TOPSECRET\\))"), TextRemains),
        ["operand of an operator that shows nothing"] = (Secret, () => Elsewhere(Secret, content: "(TOPSECRET) 5 Tj"), TextRemains),
        ["palette of an inline image"] = (Secret, () => Elsewhere(Secret, content: "BI /W 1 /H 1 /BPC 8 /CS [/I /RGB 2 (TOPSECRET)] ID a EI\n0 g"), TextRemains),
        ["palette of a colour space"] = (Secret, () => Elsewhere(Secret, page: "/XX [/Indexed /DeviceRGB 2 (TOPSECRET)]"), TextRemains),
        ["identifier"] = (Secret, () => Elsewhere(Secret, page: "/XX << /ID (TOPSECRET) >>"), TextRemains),
        ["text in the place of a date"] = (Secret, () => Elsewhere(Secret, "/M (TOPSECRET)"), TextRemains),
        ["destination name"] = (Secret, () => Elsewhere(Secret, "/Dest /TOPSECRET"), TextRemains),
        ["button state name"] = (Secret, () => Elsewhere(Secret, "/AP << /N << /TOPSECRET 9 0 R >> >>", extra: [Raw(FormHead, "0 g")]), TextRemains),
        ["private string of a font"] = (Secret, () => Elsewhere(Secret, "/AP << /N 9 0 R >>", extra: [Raw(FormHead + "/Resources << /Font << /F2 10 0 R >> >>", "BT /F2 9 Tf 1 1 Td (a) Tj ET"), Helvetica.Replace(">>", "/XX (TOPSECRET) >>", StringComparison.Ordinal)]), TextRemains),
        ["stream under a private key"] = (Secret, () => Elsewhere(Secret, page: "/XX 9 0 R", extra: [Raw("", "was TOPSECRET")]), TextRemains),
        ["stream of an unknown kind"] = (Secret, () => Elsewhere(Secret, page: "/XX 9 0 R", extra: [Raw("", "nothing legible")]), Unchecked),
        ["damaged stream of an unknown kind"] = (Secret, () => Elsewhere(Secret, page: "/XX 9 0 R", extra: [Raw("/Filter /FlateDecode", "not a deflate stream")]), UnreadableKept),
        ["file attached without its usual entry"] = (Secret, () => Elsewhere(Secret, "/FS << /Type /Filespec /F (a.txt) /XX 9 0 R >>", extra: [Raw("", "TOPSECRET")]), TextRemains),
        ["attached file"] = (Secret, () => Elsewhere(Secret, "/FS << /F (a.txt) /EF << /F 9 0 R >> >>", extra: [Raw("", "TOPSECRET")]), EmbeddedKept),
        ["removed word in a longer one"] = ("Monsieur Zorgl", () => Elsewhere("Monsieur Zorgl", "/Contents (ledossierzorglfinal)"), Similar),
        ["removed line in a longer word"] = ("Zorglubix", () => Elsewhere("Zorglubix", "/Contents (ledossierzorglubixfinal)"), TextRemains),
        ["removed word in a file name"] = ("Zorglubix", () => Elsewhere("Zorglubix", "/Contents (dossierZorglubix2026.docx)"), TextRemains),
        ["short word"] = ("Bob", () => Elsewhere("Bob", "/Contents (Bob est malade)"), Similar),
        ["short word of a line"] = ("Monsieur Li", () => Elsewhere("Monsieur Li", "/Contents (voir Li)"), Similar),
        ["short word on its own"] = ("Bob", () => Elsewhere("Bob", "/Contents (Bob)"), TextRemains),
        ["part of a number"] = ("BE68 5390 0754 7034", () => Elsewhere("BE68 5390 0754 7034", "/Contents (compte 0754-7034)"), TextRemains),
        ["signature"] = (Secret, () => Elsewhere(Secret, "/FT /Sig /T (s) /V << /ByteRange [0 1 2 3] /Contents <3000> >>"), "RedactSignatureKept"),
        ["damaged content of the page"] = (Secret, () => Elsewhere(Secret, extra: [Raw("/Filter /FlateDecode", "not a deflate stream")]).Replacing("/Contents 6 0 R", "/Contents [6 0 R 9 0 R]"), UnreadableKept),
        ["letters no font names, in a note"] = (Secret, () => Elsewhere(Secret, "/AP << /N 9 0 R >>", extra: [Raw(FormHead + "/Resources << /Font << /F9 10 0 R >> >>", "BT /F9 9 Tf 1 1 Td (ab) Tj ET"), Unmapped]), "RedactTextUnreadable"),
    };

    // The names of its glyphs are numbers: they do not say what letters they are.
    private const string Unmapped = "<< /Type /Font /Subtype /Type1 /BaseFont /ABCDEF+Foo /Encoding << /Differences [97 /g12 /g13] >> /FirstChar 97 /LastChar 98 /Widths [500 500] >>";

    public static TheoryData<string> RepeatNames() => [.. Repeats.Keys];

    [Theory]
    [MemberData(nameof(RepeatNames))]
    public void What_stays_on_another_page_is_reported_with_its_number(string name)
    {
        var (text, source, code) = Repeats[name];

        var byArea = Redact(source());
        var byText = PdfRedactor.RedactText(PdfDocument.Open(source()), text, options: RedactionPdf.Comparing);

        Assert.True(byArea.RemovedGlyphs == text.Length && byText.RemovedGlyphs == text.Length, "The text of the area is not removed.");
        Assert.Contains(byArea.GapDetails, g => g.Code == code && g.Arguments.Contains("2"));
        Assert.Contains(byText.GapDetails, g => (g.Code == code || (code == Similar && g.Code == TextRemains)) && g.Arguments.Contains("2"));
    }

    /// <summary>What the area of page 1 takes away without its letters being those of the page: the title of the document
    /// repeats it.</summary>
    private static readonly Dictionary<string, (Func<byte[]> Source, string Code)> Learned = new(StringComparer.Ordinal)
    {
        ["pattern"] = (() => TwoPages(FillPattern, Public, "<< /Pattern << /P1 8 0 R >> >>", [Raw(TilingHead + OwnFont, SecretText)]), MetadataRemoved),
        ["appearance of an annotation"] = (() => TwoPages(Public, Public, FontOnly, [Annotation("Stamp", InArea, "/AP << /N 9 0 R >>"), SecretForm()], page1: "/Annots [8 0 R]"), MetadataRemoved),
        ["rich text of an annotation"] = (() => Noted("/RC (<p>TOP<b>SECRET</b></p>)"), MetadataRemoved),
        ["rich text stream of an annotation"] = (() => Noted("/RC 9 0 R", Raw("", "<p>TOPSECRET</p>")), MetadataRemoved),
        ["caption of a button"] = (() => Noted("/MK << /CA (TOPSECRET) >>"), MetadataRemoved),
        ["author of a note"] = (() => Noted("/T (TOPSECRET)"), "RedactSimilarMetadataKept"),
        ["subject of a note"] = (() => Noted("/Subj (TOPSECRET)"), "RedactSimilarMetadataKept"),
        ["target of a link"] = (() => Noted("/A << /S /URI /URI (File TOPSECRET) >>"), "RedactSimilarMetadataKept"),
        ["replacement text"] = (() => TwoPages("/Span << /ActualText (TOPSECRET) >> BDC BT /F1 12 Tf 10 20 Td (T.S.) Tj ET EMC", Public, FontOnly, []), "RedactSimilarMetadataKept"),
        ["replacement text of a pattern"] = (() => TwoPages(FillPattern, Public, "<< /Pattern << /P1 8 0 R >> >>", [Raw(TilingHead + OwnFont, "/Span << /ActualText (TOPSECRET) >> BDC BT /F1 12 Tf 10 20 Td (T.S.) Tj ET EMC")]), "RedactSimilarMetadataKept"),
        ["letters no font names"] = (() => TwoPages("BT /F9 12 Tf 10 20 Td (ab) Tj ET", Public, "<< /Font << /F9 8 0 R >> >>", [Unmapped]), RemovedUnread),
        ["letters of a composite font without a map"] = (() => TwoPages("BT /F9 12 Tf 10 20 Td <00010002> Tj ET", Public, "<< /Font << /F9 8 0 R >> >>",
            ["<< /Type /Font /Subtype /Type0 /BaseFont /Foo /Encoding /Identity-H /DescendantFonts [<< /Type /Font /Subtype /CIDFontType2 /BaseFont /Foo /DW 600 >>] >>"]), RemovedUnread),
        ["damaged form"] = (() => TwoPages("/X1 Do", Public, WithForm, [Raw(FormHead + "/Filter /FlateDecode", "not a deflate stream")]), RemovedUnread),
        ["letters no font names, in a stamp"] = (() => TwoPages(Public, Public, FontOnly,
            [Annotation("Stamp", InArea, "/AP << /N 9 0 R >>"), Raw(FormHead + "/Resources << /Font << /F9 10 0 R >> >>", "BT /F9 9 Tf 1 1 Td (ab) Tj ET"), Unmapped], page1: "/Annots [8 0 R]"), RemovedUnread),
    };

    private static byte[] Noted(string entries, params object[] extra) => TwoPages(Public, Public, FontOnly, [Annotation("Text", InArea, entries), .. extra], page1: "/Annots [8 0 R]");

    public static TheoryData<string> LearnedNames() => [.. Learned.Keys];

    [Theory]
    [MemberData(nameof(LearnedNames))]
    public void What_an_area_takes_away_is_looked_for_in_the_title(string name)
    {
        var (source, code) = Learned[name];

        var result = Redact(Titled(source(), "File TOPSECRET"));

        Assert.Contains(result.GapDetails, g => g.Code == code);
        Assert.Equal(code == MetadataRemoved, PdfDocument.Open(result.Pdf).Information.Title is null);
        Assert.DoesNotContain(Redact(Titled(source(), "Harmless")).GapDetails, g => g.Code is MetadataRemoved or "RedactSimilarMetadataKept");
    }

    [Fact]
    public void The_date_of_a_note_is_no_text()
    {
        var source = Elsewhere("2026", "/M (D:20261222010203+01'00') /CreationDate (D:2026)");

        Assert.DoesNotContain(PdfRedactor.RedactText(PdfDocument.Open(source), "2026", options: RedactionPdf.Comparing).GapDetails, g => g.Code is TextRemains or Similar);
    }

    // The deflate data ends before its last block does, or is corrupt: the first letters read are not the whole.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_damaged_form_under_an_area_leaves_whole(bool cut)
    {
        var data = Deflated(SecretText + "\n" + string.Concat(Enumerable.Range(0, 200).Select(i => i.ToString(CultureInfo.InvariantCulture) + " g ")));
        data = cut ? data[..(data.Length / 2)] : [.. data[..^20], .. Enumerable.Repeat((byte)0xFF, 20)];
        var source = TwoPages("/X1 Do", Public, WithForm, [RawPdf.Stream(FormHead + OwnFont + "/Filter /FlateDecode", data)]);

        var result = Redact(source);

        AssertGone(source, result);
        Assert.Contains(result.GapDetails, g => g.Code == "RedactUndecodableForms" && g.Arguments.SequenceEqual(["1"]));
        Assert.DoesNotContain("FlateDecode /Resources", System.Text.Encoding.Latin1.GetString(result.Pdf), StringComparison.Ordinal);
    }

    [Fact]
    public void A_template_page_a_link_leads_to_is_not_copied()
    {
        var source = Elsewhere(Secret, "/A << /S /GoTo /D [9 0 R /Fit] >>", extra: ["<< /Type /Template /MediaBox [0 0 9 9] /Contents 10 0 R >>", Raw("", SecretText)]);

        AssertGone(source, Redact(source));
    }

    [Theory]
    [InlineData("<?xml version='1.0'?><r><t>&#84;OP</t><t>x<b>TOP</b>SECRET</t></r>")]
    [InlineData("<r>TOP&#83;ECRET")]
    [InlineData("<r a='TOP&#83;ECRET'/>")]
    public void Metadata_written_with_references_or_tags_is_dropped_whatever_its_type(string packet)
    {
        var source = TwoPages(SecretText, Public, FontOnly, [Raw("/Type 9 0 R", packet), "/Metadata"], page2: "/Metadata 8 0 R");

        var result = Redact(source);

        Assert.Contains(result.GapDetails, g => g.Code == MetadataRemoved);
        Assert.DoesNotContain(packet, System.Text.Encoding.Latin1.GetString(result.Pdf), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(90)]
    [InlineData(180)]
    [InlineData(270)]
    public void Vertical_text_leaves_where_it_is_drawn(int rotation)
    {
        // Nine letters from y = 180 down, 12 points each, centred on x = 20; the last three lie below the area.
        var source = TwoPages("BT /F9 12 Tf 20 180 Td <0054004F00500053004500430052004500540058> Tj ET", Public, "<< /Font << /F1 7 0 R /F9 8 0 R >> >>",
            ["<< /Type /Font /Subtype /Type0 /BaseFont /Foo /Encoding /Identity-V /DescendantFonts [<< /Type /Font /Subtype /CIDFontType2 /BaseFont /Foo /DW 1000 >>] /ToUnicode 9 0 R >>",
             Raw("", "1 begincodespacerange <0000> <FFFF> endcodespacerange 1 beginbfrange <0020> <007E> <0020> endbfrange")], page1: $"/Rotate {rotation}");

        var byArea = Redact(source, new PdfRedaction(1, new PdfRectangle(10, 109, 30, 185)));
        var beside = Redact(source, new PdfRedaction(1, new PdfRectangle(40, 100, 190, 199)));
        var byText = PdfRedactor.RedactText(PdfDocument.Open(source), Secret, options: RedactionPdf.Comparing);

        Assert.Equal(("TOPSEC", "RETX"), (byArea.RemovedText, PdfDocument.Open(byArea.Pdf).GetPage(1).Text.Replace("\n", string.Empty, StringComparison.Ordinal)));
        Assert.Equal(0, beside.RemovedGlyphs);
        Assert.Equal((Secret, "X"), (byText.RemovedText, PdfDocument.Open(byText.Pdf).GetPage(1).Text.Trim()));
        var area = Assert.Single(PdfRedactor.FindText(PdfDocument.Open(source), Secret)).Area;
        Assert.InRange(area.Left, 14, 20);
        Assert.InRange(area.Right, 20, 26);
        Assert.InRange(area.Top, 170, 181);
        Assert.InRange(area.Bottom, 72, 85);
        var last = PdfDocument.Open(source).GetPage(1).Letters[^1];
        var kept = PdfDocument.Open(byText.Pdf).GetPage(1).Letters[^1];
        Assert.Equal((last.X, last.Y), (kept.X, kept.Y));
    }

    [Fact]
    public void Vertical_metrics_and_the_mode_of_an_embedded_map_place_the_letters()
    {
        // W2 moves the second letter down by half a size only, and hangs it from its left edge.
        var source = TwoPages("BT /F9 10 Tf 100 150 Td [<00410042> 1000 <0043>] TJ ET", Public, "<< /Font << /F1 7 0 R /F9 8 0 R >> >>",
            ["<< /Type /Font /Subtype /Type0 /BaseFont /Foo /Encoding 10 0 R /DescendantFonts [<< /Type /Font /Subtype /CIDFontType2 /BaseFont /Foo /DW 1000 /DW2 [900 -2000] /W2 [66 [-500 0 900] 70 71 -1000 0 0] >>] /ToUnicode 9 0 R >>",
             Raw("", "1 begincodespacerange <0000> <FFFF> endcodespacerange 1 beginbfrange <0020> <007E> <0020> endbfrange"),
             Raw("/Type /CMap", "/WMode 1 def 1 begincodespacerange <0000> <FFFF> endcodespacerange 1 begincidrange <0000> <FFFF> 0 endcidrange")]);

        var letters = PdfDocument.Open(source).GetPage(1).Letters;

        Assert.Equal([(100.0, 150.0), (100, 130), (100, 115)], letters.Select(l => (Math.Round(l.X, 3), Math.Round(l.Y, 3))));
        Assert.Equal([95.0, 100, 95], letters.Select(l => Math.Round(l.BoundingBox.Left, 3)));
        Assert.All(letters, l => Assert.Equal(-90, l.Rotation));
    }

    [Theory]
    [InlineData("/90ms-RKSJ-H", true)]
    [InlineData("/Identity-H", false)]
    public void Text_whose_place_cannot_be_computed_is_reported(string encoding, bool reported)
    {
        var source = TwoPages("BT /F9 12 Tf 10 150 Td <41424344> Tj ET", Public, "<< /Font << /F1 7 0 R /F9 8 0 R >> >>",
            [$"<< /Type /Font /Subtype /Type0 /BaseFont /Foo /Encoding {encoding} /DescendantFonts [<< /Type /Font /Subtype /CIDFontType2 /BaseFont /Foo /W [1 [500]] >>] >>"]);

        Assert.Equal(reported, Redact(source).GapDetails.Any(g => g.Code == "RedactTextMayRemainUnderArea"));
    }

    [Theory]
    [InlineData("ZORGLU\\002X", "ZORGLUFIX")] // the ligature fi, looked for as two letters
    [InlineData("H\\351l\\350ne", "He\u0301le\u0300ne")] // accents looked for decomposed
    [InlineData("Jean\\240Paul", "Jean Paul")] // a no-break space
    [InlineData("Jean\\255ne", "Jeanne")] // a soft hyphen
    public void A_text_is_found_whatever_the_form_of_its_letters(string shown, string sought)
    {
        var source = TwoPages($"BT /F2 12 Tf 10 20 Td ({shown}) Tj ET", Public, "<< /Font << /F1 7 0 R /F2 8 0 R >> >>",
            ["<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding << /BaseEncoding /WinAnsiEncoding /Differences [2 /fi] >> /ToUnicode 9 0 R >>",
             Raw("", "1 begincodespacerange <00> <FF> endcodespacerange 1 beginbfrange <20> <FF> <0020> endbfrange 1 beginbfchar <02> <FB01> endbfchar")]);

        var byText = PdfRedactor.RedactText(PdfDocument.Open(source), sought, ignoreCase: true, options: RedactionPdf.Comparing);
        var byPattern = PdfRedactor.RedactText(PdfDocument.Open(source), new Regex(sought, RegexOptions.IgnoreCase, TimeSpan.FromSeconds(5)), options: RedactionPdf.Comparing);

        foreach (var result in new[] { byText, byPattern })
        {
            Assert.True(result.RemovedGlyphs > 5, "The text is not found.");
            Assert.Empty(PdfDocument.Open(result.Pdf).GetPage(1).Text.Trim());
        }
    }

    [Theory]
    [InlineData("(BE68 5390) Tj 0 -14 Td (0754 7034)", "BE\\d\\d \\d{4} \\d{4} \\d{4}")]
    [InlineData("(Zorglu-) Tj 0 -14 Td (bix)", "Zorglubix")]
    public void A_pattern_that_runs_over_two_lines_is_reported(string shown, string pattern)
    {
        var source = TwoPages(Public, $"BT /F1 12 Tf 10 80 Td {shown} Tj ET", FontOnly, []);

        var result = PdfRedactor.RedactText(PdfDocument.Open(source), new Regex(pattern, RegexOptions.None, TimeSpan.FromSeconds(5)), options: RedactionPdf.Comparing);

        Assert.Equal(0, result.RemovedGlyphs);
        Assert.Contains(result.GapDetails, g => g.Code == TextRemains && g.Arguments.SequenceEqual(["2"]));
    }

    [Fact]
    public void A_text_whose_letters_are_set_apart_is_reported()
    {
        var letters = string.Concat(Secret.Select((c, i) => (c, i)).Reverse().Select(l => $"BT /F1 12 Tf {10 + (l.i * 12) + (l.i % 2 * 5)} 80 Td ({l.c}) Tj ET\n"));

        var result = PdfRedactor.RedactText(PdfDocument.Open(TwoPages(letters, Public, FontOnly, [])), Secret, options: RedactionPdf.Comparing);

        Assert.Contains(result.GapDetails, g => g.Code == TextRemains && g.Arguments.SequenceEqual(["1"]));
    }

    [Fact]
    public void A_text_drawn_beside_the_page_is_reported()
    {
        var result = Redact(TwoPages(SecretText + " BT /F1 12 Tf 400 400 Td (TOPSECRET) Tj ET", Public, FontOnly, []));

        Assert.Contains(result.GapDetails, g => g.Code == TextRemains && g.Arguments.SequenceEqual(["1"]));
    }

    [Fact]
    public void A_pattern_that_takes_too_long_on_a_note_is_reported_as_a_text_not_checked()
    {
        var source = TwoPages(Public, Public, FontOnly, [Annotation("Text", Outside, $"/Contents ({new string('a', 60)}!)")], page2: "/Annots [8 0 R]");

        var result = PdfRedactor.RedactText(PdfDocument.Open(source), new Regex("(a+)+$", RegexOptions.None, TimeSpan.FromMilliseconds(50)), options: RedactionPdf.Comparing);

        Assert.Contains(result.GapDetails, g => g.Code == Unchecked && g.Arguments.SequenceEqual(["2"]));
    }

    // Everyday words, small numbers, another author's note, the language and the fonts of a form: nothing to report.
    [Theory]
    [InlineData("Le total de la page 12", "/Contents (Voir la page 12 et le reste du dossier) /T (Clerk)", TextRemains)]
    [InlineData("Montant 12 EUR le 3 mai", "/Contents (12 lignes, le 3 juin) /T (Clerk) /DA (/Helv 12 Tf 0 g)", "")]
    [InlineData("et la suite de", "/Contents (la, le, de et du) /Lang (fr-FR)", "")]
    public void Common_words_are_not_reported(string removed, string entries, string expected)
    {
        var result = Redact(Elsewhere(removed, entries));

        Assert.Equal(expected.Length == 0 ? [] : [expected], result.GapDetails.Select(g => g.Code));
    }

    [Fact]
    public void The_other_notes_of_the_author_of_a_removed_one_are_not_reported()
    {
        var source = TwoPages(Public, Public, FontOnly, [Annotation("Text", InArea, "/Contents (Rien) /T (Jeanne Clerk) /Subj (Note)"), Annotation("Text", Outside, "/Contents (Autre note) /T (Jeanne Clerk)")], page1: "/Annots [8 0 R 9 0 R]")
            .Replacing("/Root 1 0 R", "/Root 1 0 R /Info << /Author (Jeanne Clerk) >>");

        Assert.Empty(Redact(source).Gaps);
        Assert.Contains(Redact(source.Replacing("(Autre note)", "(Dixit Clerk)")).GapDetails, g => g.Code == Similar);
    }

    // The states of forms and soft masks set again and again at the same place are worked out once.
    [Theory]
    [InlineData("/G1 gs\n")]
    [InlineData("/X1 Do\n")]
    public void A_drawing_repeated_thousands_of_times_is_followed_once(string operation)
    {
        var drawing = RawPdf.Stream(FormHead + OwnFont + MaskGroup + "/Filter /FlateDecode", Deflated(string.Concat(Enumerable.Repeat("199 199 1 1 re f\n", 4000)) + SecretText));
        var source = TwoPages(string.Concat(Enumerable.Repeat(operation, 4000)) + SecretText, Public,
            "<< /Font << /F1 7 0 R >> /XObject << /X1 8 0 R >> /ExtGState << /G1 << /SMask << /S /Luminosity /G 8 0 R >> >> >> >>", [drawing]);
        var clock = Stopwatch.StartNew();

        var result = Redact(source);

        // It took more than half a minute when each one was rewritten; the bound leaves room for a busy machine.
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(10), $"{clock.Elapsed.TotalSeconds:0.0} s");
        AssertGone(source, result);
        Assert.Equal(2 * Secret.Length, result.RemovedGlyphs);
        Assert.True(result.Pdf.Length < 50_000, "The rewritten drawing is stored more than once.");
    }

    // Forms that draw a form five times each, one inside the other, each at its own place.
    [Fact]
    public void Forms_that_multiply_without_end_are_given_up_and_reported()
    {
        const int depth = 11;
        var forms = Enumerable.Range(0, depth).Select(i => (object)Raw($"{FormHead} /Resources << /XObject << /X1 {9 + i} 0 R >> >>",
            string.Concat(Enumerable.Range(1, 5).Select(k => FormattableString.Invariant($"q 1 0 0 1 {k * Math.Pow(5, i) / 1e6:0.000000} 0 cm /X1 Do Q\n")))));
        var source = TwoPages("/X1 Do", Public, WithForm, [.. forms, SecretForm()]);

        var result = Redact(source);
        var byText = PdfRedactor.RedactText(PdfDocument.Open(source), Secret, options: RedactionPdf.Comparing);

        Assert.Contains(result.GapDetails, g => g.Code == "RedactFormsNestedTooDeep");
        Assert.Contains(result.GapDetails, g => g.Code == RemovedUnread);
        Assert.Contains(byText.GapDetails, g => g.Code == Unchecked && g.Arguments.SequenceEqual(["1"]));
        Assert.InRange(PdfDocument.Open(source).GetPage(1).Letters.Count, 100_000, 600_000);
    }

    [Fact]
    public void The_pages_of_a_gap_are_listed_in_ranges()
    {
        var source = Elsewhere(Secret, "/Contents (TOPSECRET)");
        var document = PdfDocument.Open(source);

        var gap = Assert.Single(PdfRedactor.Redact(document, [new PdfRedaction(1, Area)], RedactionPdf.Comparing).GapDetails);

        Assert.Equal(["2"], gap.Arguments);
        Assert.EndsWith("(page(s) 2)", gap.Message, StringComparison.Ordinal);
        Assert.EndsWith("(page(s) 2)", gap.Describe(CultureInfo.GetCultureInfo("fr")), StringComparison.Ordinal);
    }
}
