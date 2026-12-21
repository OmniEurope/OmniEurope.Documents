// SPDX-License-Identifier: EUPL-1.2
using System.Globalization;
using System.IO.Compression;
using System.Text;
using LyraEuropa.Documents.Imaging;
using LyraEuropa.Documents.Pdf;
using LyraEuropa.Documents.Pdf.Editing;
using LyraEuropa.Documents.Pdf.Objects;
using LyraEuropa.Documents.Pdf.Rendering;
using LyraEuropa.Documents.Pdf.Text;

namespace LyraEuropa.Documents.Tests.Pdf;

/// <summary>What a redaction removes must be in no object of the new file, whatever path reaches it, and what stays
/// because it is drawn outside the areas must be reported. The tests read the objects of the file, not only its text.</summary>
public sealed class PdfRedactionLeakTests
{
    private const string Secret = "TOPSECRET";
    private const string Helvetica = "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>";
    private const string StillDrawn = "RedactContentStillDrawnElsewhere";
    private const string TextRemains = "RedactTextRemainsElsewhere";
    private const string MetadataRemoved = "RedactMetadataRemoved";
    private const string EmbeddedKept = "RedactEmbeddedFilesKept";

    // The secret is drawn between y = 10 and y = 40 in every document of these tests.
    private static readonly PdfRectangle Area = new(0, 0, 200, 45);
    private static readonly PdfRectangle TopHalf = new(0, 25, 200, 45);

    private const string FormHead = "/Type /XObject /Subtype /Form /BBox [0 0 200 200] ";
    private const string TilingHead = "/Type /Pattern /PatternType 1 /PaintType 1 /TilingType 1 /BBox [0 0 100 40] /XStep 100 /YStep 40 ";
    private const string OwnFont = "/Resources << /Font << /F1 7 0 R >> >>";
    private const string FontOnly = "<< /Font << /F1 7 0 R >> >>";
    private const string WithForm = "<< /Font << /F1 7 0 R >> /XObject << /X1 8 0 R >> >>";
    private const string SecretText = "BT /F1 12 Tf 10 20 Td (TOPSECRET) Tj ET";
    private const string Public = "BT /F1 12 Tf 10 150 Td (Public) Tj ET\n";
    private const string DrawImage = "q 90 0 0 30 10 10 cm /X1 Do Q";
    private const string FillPattern = "/Pattern cs /P1 scn 0 0 100 40 re f";
    private const string GlyphOfText = "1000 0 0 0 1000 1000 d1 BT /F1 200 Tf (TOPSECRET) Tj ET";
    private const string MaskGroup = "/Group << /S /Transparency /CS /DeviceGray >>";

    private static byte[] SecretForm(string extra = "") => Raw(FormHead + OwnFont + extra, SecretText);

    // 9 x 2 grey pixels: the first row spells the secret, the second does not.
    private static byte[] SecretImage(string extra = "") =>
        Raw("/Type /XObject /Subtype /Image /Width 9 /Height 2 /ColorSpace /DeviceGray /BitsPerComponent 8 " + extra, "TOPSECRETpublicrow");

    private static byte[] Raw(string dictionary, string data) => RawPdf.Stream(dictionary, RawPdf.Ascii(data));

    private static string Annotation(string subtype, string rect, string entries) => $"<< /Type /Annot /Subtype /{subtype} /Rect [{rect}] {entries} >>";

    private const string InArea = "10 10 90 30";
    private const string Outside = "100 100 120 120";

    // Two pages with contents 5 and 6; object 7 is Helvetica, the extra objects start at 8.
    private static byte[] TwoPages(string first, string second, string resources, object[] extra, bool inherited = false, string page1 = "", string page2 = "", string catalog = "")
    {
        var (onTree, onPage) = inherited ? ("/Resources " + resources, "") : ("", "/Resources " + resources);
        return RawPdf.Objects(
        [
            "<< /Type /Catalog /Pages 2 0 R " + catalog + " >>",
            "<< /Type /Pages /Kids [3 0 R 4 0 R] /Count 2 " + onTree + " >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 200 200] /Contents 5 0 R " + onPage + page1 + " >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 200 200] /Contents 6 0 R " + onPage + page2 + " >>",
            Raw("", first),
            Raw("", second),
            Helvetica,
            .. extra,
        ]);
    }

    private static PdfRedactionResult Redact(byte[] source, params PdfRedaction[] areas) =>
        PdfRedactor.Redact(PdfDocument.Open(source), areas.Length == 0 ? [new PdfRedaction(1, Area)] : areas);

    private static void AssertGone(byte[] source, PdfRedactionResult result)
    {
        Assert.NotEmpty(PdfLeakScan.Find(source, Secret));
        Assert.Equal([], PdfLeakScan.Find(result.Pdf, Secret));
        Assert.DoesNotContain(result.GapDetails, g => g.Code is StillDrawn or TextRemains);
    }

    private static byte[] Pixels(byte[] pdf, int page) =>
        PdfRenderer.Render(PdfDocument.Open(pdf).GetPage(page), new PdfRenderOptions { Dpi = 72 }, TestContext.Current.CancellationToken).Image.ConvertTo(ImageColorType.Rgba).Pixels;

    public static TheoryData<string, bool, bool> SharedResources()
    {
        var data = new TheoryData<string, bool, bool>();
        foreach (var kind in new[] { "form", "image", "image part" })
        {
            foreach (var inherited in new[] { true, false })
            {
                data.Add(kind, inherited, true);
                data.Add(kind, inherited, false);
            }
        }

        return data;
    }

    // Pages 1 and 2 share one resource dictionary that names the drawing; only page 1 draws it.
    [Theory]
    [MemberData(nameof(SharedResources))]
    public void A_drawing_redacted_on_one_page_is_not_kept_by_the_resources_another_page_shares(string kind, bool inherited, bool allPages)
    {
        var form = kind == "form";
        var source = TwoPages(Public + (form ? "/X1 Do" : DrawImage), Public, "9 0 R", [form ? SecretForm() : SecretImage(), WithForm], inherited);
        var area = kind == "image part" ? TopHalf : Area;

        var result = Redact(source, allPages ? [new PdfRedaction(1, area), new PdfRedaction(2, area)] : [new PdfRedaction(1, area)]);

        AssertGone(source, result);
        Assert.Equal((form ? 9 : 0, kind == "image" ? 1 : 0, kind == "image part" ? 1 : 0), (result.RemovedGlyphs, result.RemovedImages, result.BlankedImages));
        if (!allPages)
        {
            Assert.Equal(Pixels(source, 2), Pixels(result.Pdf, 2));
        }
    }

    [Theory]
    [InlineData("/Annots [8 0 R 9 0 R]", "")]
    [InlineData("/Annots [8 0 R]", "/Annots [9 0 R]")]
    public void A_removed_note_takes_its_popup_outside_the_area_with_it(string page1, string page2)
    {
        var source = TwoPages(Public, Public, FontOnly,
            [Annotation("Text", InArea, "/Contents (TOPSECRET) /Popup 9 0 R"), Annotation("Popup", Outside, "/Parent 8 0 R")], page1: page1, page2: page2);

        var result = Redact(source);

        AssertGone(source, result);
        Assert.Equal(2, result.RemovedAnnotations);
    }

    /// <summary>Documents whose secret lies under the area of page 1 and is reached by another path too.</summary>
    private static readonly Dictionary<string, Func<byte[]>> Sources = new(StringComparer.Ordinal)
    {
        ["form named twice, drawn once"] = () => TwoPages("/X1 Do", Public, "<< /Font << /F1 7 0 R >> /XObject << /X1 8 0 R /X2 8 0 R >> >>", [SecretForm()]),
        ["form copied under another number and never drawn"] = () => TwoPages("/X1 Do", Public, "<< /Font << /F1 7 0 R >> /XObject << /X1 8 0 R /X2 9 0 R >> >>", [SecretForm(), SecretForm()]),
        ["form nested in a form"] = () => TwoPages("/X2 Do", Public, "9 0 R", [SecretForm(), "<< /Font << /F1 7 0 R >> /XObject << /X1 8 0 R /X2 10 0 R >> >>", Raw(FormHead + "/Resources 9 0 R", "/X1 Do")]),
        ["form without resources"] = () => TwoPages("/X1 Do", Public, "9 0 R", [Raw(FormHead, SecretText), WithForm], inherited: true),
        ["private data and metadata of a form"] = () => TwoPages("/X1 Do", Public, WithForm,
            [SecretForm("/PieceInfo << /App << /Private (TOPSECRET) >> >> /Metadata 9 0 R /AF [10 0 R]"), Raw("/Type /Metadata /Subtype /XML", "<x>TOPSECRET</x>"), "<< /Type /Filespec /F (TOPSECRET.txt) >>"]),
        ["alternate of an image"] = () => TwoPages(DrawImage, "q 9 0 0 9 100 100 cm /X2 Do Q", "<< /XObject << /X1 8 0 R /X2 9 0 R >> >>",
            [SecretImage(), Raw("/Type /XObject /Subtype /Image /Width 1 /Height 1 /ColorSpace /DeviceGray /BitsPerComponent 8 /Alternates [<< /Image 8 0 R >>]", "0")]),
        ["soft mask of an image"] = () => TwoPages(DrawImage, Public, "<< /Font << /F1 7 0 R >> /XObject << /X1 8 0 R /M 9 0 R >> >>",
            [Raw("/Type /XObject /Subtype /Image /Width 9 /Height 2 /ColorSpace /DeviceGray /BitsPerComponent 8 /SMask 9 0 R", "xxxxxxxxxxxxxxxxxx"), SecretImage()]),
        ["tiling pattern"] = () => TwoPages(FillPattern, Public, "9 0 R", [Raw(TilingHead + OwnFont, SecretText), "<< /Font << /F1 7 0 R >> /Pattern << /P1 8 0 R >> >>"], inherited: true),
        ["image of a tiling pattern"] = () => TwoPages(FillPattern, Public, "10 0 R",
            [SecretImage(), Raw(TilingHead + "/Resources << /XObject << /X1 8 0 R >> >>", DrawImage), "<< /Font << /F1 7 0 R >> /Pattern << /P1 9 0 R >> /XObject << /X1 8 0 R >> >>"], inherited: true),
        ["soft mask of a graphics state"] = () => TwoPages("/G1 gs 0 0 200 200 re f", Public, "9 0 R",
            [SecretForm(MaskGroup), "<< /Font << /F1 7 0 R >> /ExtGState << /G1 << /SMask << /S /Luminosity /G 8 0 R >> >> >> >>"], inherited: true),
        ["glyph of a Type 3 font drawing text"] = () => TwoPages("BT /T3 10 Tf 10 20 Td (a) Tj ET", Public, "10 0 R", [Raw("", GlyphOfText), Type3("8 0 R"), "<< /Font << /F1 7 0 R /T3 9 0 R >> >>"], inherited: true),
        ["glyph of a Type 3 font drawing an image"] = () => TwoPages("BT /T3 10 Tf 10 20 Td (a) Tj ET", Public, "11 0 R",
            [Raw("", "1000 0 d0 1000 0 0 1000 0 0 cm /X1 Do"), Type3("8 0 R", "/XObject << /X1 10 0 R >>"), SecretImage(), "<< /Font << /F1 7 0 R /T3 9 0 R >> /XObject << /X1 10 0 R >> >>"], inherited: true),
        ["font set by a graphics state"] = () => TwoPages("/G1 gs BT 10 20 Td (TOPSECRET) Tj ET", Public, "<< /Font << /F1 7 0 R >> /ExtGState << /G1 << /Font [7 0 R 12] >> >> >>", []),
        ["content stream parts"] = () => TwoPages("", Public, FontOnly, [Raw("", SecretText)], page1: "/PieceInfo << /App << /Private [8 0 R] >> >>").Replacing("/Contents 5 0 R", "/Contents [5 0 R 8 0 R]"),
        ["replacement text around drawn outlines"] = () => TwoPages("/Span << /ActualText (TOPSECRET) >> BDC 10 10 50 20 re f EMC", Public, FontOnly, []),
        ["replacement text around an inline image"] = () => TwoPages("/Span << /Alt (TOPSECRET) >> BDC q 9 0 0 9 10 10 cm BI /W 1 /H 1 /CS /G /BPC 8 ID A\nEI Q EMC", Public, FontOnly, []),
        ["replacement text around a form of outlines"] = () => TwoPages("/Span << /Alt (TOPSECRET) >> BDC /X1 Do EMC", Public, WithForm, [Raw(FormHead, "10 10 50 20 re f")]),
        ["named replacement text nobody uses"] = () => TwoPages(SecretText, Public, "<< /Font << /F1 7 0 R >> /Properties << /P1 8 0 R >> >>", ["<< /ActualText (TOPSECRET) >>"]),
        ["associated file of marked content"] = () => TwoPages("/AF /P1 BDC " + SecretText + " EMC", Public, "<< /Font << /F1 7 0 R >> /Properties << /P1 8 0 R >> >>",
            ["[<< /Type /Filespec /F (TOPSECRET.xml) /EF << /F 9 0 R >> >>]", Raw("/Type /EmbeddedFile", Secret)]),
        ["associated file of the page"] = () => TwoPages(SecretText, Public, FontOnly, [Raw("/Type /EmbeddedFile", Secret)], page1: "/AF [<< /Type /Filespec /F (TOPSECRET.txt) /EF << /F 8 0 R >> >>]"),
        ["thumbnail shared by two pages"] = () => TwoPages(SecretText, Public, FontOnly, [SecretImage()], page1: "/Thumb 8 0 R", page2: "/Thumb 8 0 R"),
        ["string shown by the wrong operator"] = () => TwoPages("BT /F1 12 Tf 10 20 Td (TOPSECRET) TJ ET", Public, FontOnly, []),
        ["reply to a removed note"] = () => TwoPages(Public, Public, FontOnly,
            [Annotation("Text", InArea, "/Contents (TOPSECRET)"), Annotation("Text", Outside, "/Contents (Yes, TOPSECRET) /IRT 8 0 R"), Annotation("Text", Outside, "/Contents (TOPSECRET again) /IRT 9 0 R")], page1: "/Annots [8 0 R 9 0 R 10 0 R]"),
        ["member of the group of a removed note"] = () => TwoPages(Public, Public, FontOnly,
            [Annotation("Text", InArea, "/Contents (TOPSECRET)"), Annotation("Caret", Outside, "/IRT 8 0 R /RT /Group")], page1: "/Annots [8 0 R 9 0 R]"),
        ["appearance of a removed annotation named by the page"] = () => TwoPages(Public, Public, "<< /Font << /F1 7 0 R >> /XObject << /X1 9 0 R >> >>",
            [Annotation("Stamp", InArea, "/AP << /N 9 0 R >>"), SecretForm()], page1: "/Annots [8 0 R]"),
        ["action pointing to a removed annotation"] = () => TwoPages(Public, Public, FontOnly,
            [Annotation("Text", InArea, "/Contents (TOPSECRET)"), Annotation("Link", Outside, "/A << /S /Hide /T 8 0 R >>")], page1: "/Annots [8 0 R 9 0 R]"),
        ["structure destination of a link"] = () => TwoPages(SecretText, Public, FontOnly,
            [Annotation("Link", Outside, "/A << /S /GoTo /D [3 0 R /Fit] /SD [10 0 R /Fit] >>"), "<< /Type /StructTreeRoot /K 10 0 R >>", "<< /S /Span /P 9 0 R /ActualText (TOPSECRET) >>"], page2: "/Annots [8 0 R]", catalog: "/StructTreeRoot 9 0 R"),
        ["signature that names the catalog"] = () => TwoPages(SecretText, Public, FontOnly,
            [Annotation("Widget", Outside, "/FT /Sig /T (s) /V << /Type /Sig /Reference [<< /TransformMethod /DocMDP /Data 1 0 R >>] >>"), "<< /Type /Outlines /First 10 0 R /Last 10 0 R >>", "<< /Title (TOPSECRET) /Parent 9 0 R /Dest [3 0 R /Fit] >>"],
            page2: "/Annots [8 0 R]", catalog: "/Outlines 9 0 R /Names << /Dests << /Names [(TOPSECRET) [3 0 R /Fit]] >> >> /AcroForm << /Fields [8 0 R] >>"),
        ["outline and named destinations"] = () => TwoPages(SecretText, Public, FontOnly, ["<< /Type /Outlines /First 9 0 R /Last 9 0 R >>", "<< /Title (TOPSECRET) /Parent 8 0 R /Dest [3 0 R /Fit] >>"],
            catalog: "/Outlines 8 0 R /Names << /Dests << /Names [(TOPSECRET) [3 0 R /Fit]] >> /EmbeddedFiles << /Names [(TOPSECRET) << /Type /Filespec /F (TOPSECRET) >>] >> >>"),
        ["document part metadata"] = () => TwoPages(SecretText, Public, FontOnly, ["<< /Type /DPart /DPM << /Client (TOPSECRET) >> >>"], page1: "/DPart 8 0 R"),
        ["field value above a removed widget"] = () => TwoPages(Public, Public, FontOnly,
            [
                "<< /T (person) /Kids [9 0 R 11 0 R] >>",
                "<< /FT /Tx /T (name) /V (TOPSECRET) /DV (TOPSECRET) /Parent 8 0 R /Kids [10 0 R] >>",
                Annotation("Widget", InArea, "/Parent 9 0 R /AP << /N 12 0 R >>"),
                Annotation("Widget", Outside, "/FT /Tx /T (city) /V (Lyon) /Parent 8 0 R"),
                SecretForm(),
            ],
            page1: "/Annots [10 0 R 11 0 R]"),
        ["widget of the field on no page"] = () => TwoPages(Public, Public, FontOnly,
            [
                "<< /FT /Tx /T (name) /Kids [9 0 R 10 0 R 11 0 R] >>",
                Annotation("Widget", InArea, "/Parent 8 0 R /AP << /N 12 0 R >>"),
                Annotation("Widget", Outside, "/Parent 8 0 R"),
                Annotation("Widget", InArea, "/Parent 8 0 R /AP << /N 13 0 R >>"),
                SecretForm(),
                SecretForm(),
            ],
            page1: "/Annots [9 0 R 10 0 R]"),
        ["choice of a removed radio button"] = () => TwoPages(Public, Public, FontOnly,
            [
                "<< /FT /Btn /Ff 32768 /T (status) /V /TOPSECRET /Opt [(TOPSECRET) (other)] /Kids [9 0 R 10 0 R] >>",
                Annotation("Widget", InArea, "/Parent 8 0 R /AS /TOPSECRET /AP << /N << /TOPSECRET 11 0 R >> >>"),
                Annotation("Widget", Outside, "/Parent 8 0 R /AS /Off"),
                Raw(FormHead, "0 0 9 9 re f"),
            ],
            page1: "/Annots [9 0 R 10 0 R]"),
        ["object no page reaches"] = () => TwoPages(SecretText, Public, FontOnly, ["<< /Title (TOPSECRET) >>", SecretForm()]),
        ["earlier revision"] = () => WithRevision(TwoPages(SecretText, SecretText, FontOnly, []), 6, Raw("", "BT /F1 12 Tf 10 100 Td (Revised) Tj ET")),
        ["compressed content"] = () => TwoPages("", Public, FontOnly, [RawPdf.Stream("/Filter /FlateDecode", Deflated(SecretText))]).Replacing("/Contents 5 0 R", "/Contents 8 0 R"),
    };

    private static string Type3(string glyph, string resources = "/Font << /F1 7 0 R >>") =>
        "<< /Type /Font /Subtype /Type3 /FontBBox [0 0 1000 1000] /FontMatrix [0.001 0 0 0.001 0 0] /CharProcs << /a " + glyph + " >> "
        + "/Encoding << /Type /Encoding /Differences [97 /a] >> /FirstChar 97 /LastChar 97 /Widths [1000] /Resources << " + resources + " >> >>";

    private static byte[] Deflated(string content)
    {
        using var output = new MemoryStream();
        using (var zlib = new ZLibStream(output, CompressionLevel.Optimal))
        {
            zlib.Write(RawPdf.Ascii(content));
        }

        return output.ToArray();
    }

    // The file followed by a new version of one object: the first version stays in the bytes.
    private static byte[] WithRevision(byte[] source, int number, byte[] value)
    {
        var text = Encoding.Latin1.GetString(source);
        var previous = text[(text.LastIndexOf("startxref\n", StringComparison.Ordinal) + 10)..].Split('\n')[0];
        using var output = new MemoryStream();
        output.Write(source);
        var offset = output.Position;
        output.Write(RawPdf.Ascii(string.Create(CultureInfo.InvariantCulture, $"{number} 0 obj\n")));
        output.Write(value);
        output.Write(RawPdf.Ascii("\nendobj\n"));
        var xref = output.Position;
        output.Write(RawPdf.Ascii(string.Create(CultureInfo.InvariantCulture, $"xref\n{number} 1\n{offset:D10} 00000 n \ntrailer\n<< /Size 8 /Root 1 0 R /Prev {previous} >>\nstartxref\n{xref}\n%%EOF\n")));
        return output.ToArray();
    }

    public static TheoryData<string> SourceNames() => [.. Sources.Keys];

    [Theory]
    [MemberData(nameof(SourceNames))]
    public void No_object_of_the_new_file_holds_what_was_removed(string name)
    {
        var source = Sources[name]();

        var result = Redact(source);

        AssertGone(source, result);
        Assert.Equal(Pixels(source, 2), Pixels(result.Pdf, 2));
    }

    [Theory]
    [InlineData("form")]
    [InlineData("image")]
    [InlineData("content")]
    [InlineData("pattern")]
    [InlineData("glyph")]
    [InlineData("mask")]
    public void What_another_page_still_draws_stays_right_and_is_reported(string kind)
    {
        const string glyph = "BT /T3 10 Tf 10 20 Td (a) Tj ET";
        const string masked = "/G1 gs 0 0 200 200 re f";
        var (resources, first, second, extra) = kind switch
        {
            "form" => (WithForm, "/X1 Do", "/X1 Do", new object[] { SecretForm() }),
            "image" => (WithForm, DrawImage, "q 90 0 0 30 10 100 cm /X1 Do Q", [SecretImage()]),
            "pattern" => ("<< /Pattern << /P1 8 0 R >> >>", FillPattern, FillPattern, [Raw(TilingHead + OwnFont, SecretText)]),
            "glyph" => ("<< /Font << /T3 9 0 R >> >>", glyph, glyph, [Raw("", GlyphOfText), Type3("8 0 R")]),
            "mask" => ("<< /ExtGState << /G1 << /SMask << /S /Luminosity /G 8 0 R >> >> >> >>", masked, masked, [SecretForm(MaskGroup)]),
            _ => (FontOnly, SecretText, "", []),
        };
        var source = TwoPages(first, second, resources, extra);
        source = kind == "content" ? source.Replacing("/Contents 6 0 R", "/Contents 5 0 R") : source;

        var result = Redact(source);

        Assert.Equal(Pixels(source, 2), Pixels(result.Pdf, 2));
        Assert.NotEmpty(PdfLeakScan.Find(result.Pdf, Secret));
        Assert.Contains(result.GapDetails, g => g.Code == StillDrawn);
    }

    [Fact]
    public void A_drawing_kept_beside_the_area_of_the_same_page_is_reported()
    {
        var source = TwoPages(DrawImage + "\nq 90 0 0 30 10 100 cm /X1 Do Q", Public, WithForm, [SecretImage()]);

        var result = Redact(source);

        Assert.Contains(result.GapDetails, g => g.Code == StillDrawn);
        Assert.NotEmpty(PdfLeakScan.Find(result.Pdf, Secret));
    }

    // Each redrawn copy has what the other lost: together they still hold the whole image.
    [Fact]
    public void Two_redrawn_copies_that_complete_each_other_are_reported()
    {
        var source = TwoPages(DrawImage, DrawImage, WithForm, [SecretImage()]);

        var result = Redact(source, new PdfRedaction(1, TopHalf), new PdfRedaction(2, new PdfRectangle(0, 0, 200, 25)));

        Assert.Contains(result.GapDetails, g => g.Code == StillDrawn);
    }

    [Theory]
    [InlineData("form")]
    [InlineData("image part")]
    public void A_drawing_redacted_alike_on_every_page_is_stored_once_and_leaves_no_gap(string kind)
    {
        var form = kind == "form";
        var draw = form ? "/X1 Do" : DrawImage;
        var area = form ? Area : TopHalf;
        var source = TwoPages(draw, draw, WithForm, [form ? SecretForm() : SecretImage()]);

        var result = Redact(source, new PdfRedaction(1, area), new PdfRedaction(2, area));

        AssertGone(source, result);
        var store = PdfDocument.Open(result.Pdf).Store;
        Assert.Single(store.ObjectNumbers, n => store.Resolve(new PdfReference(n, 0)) is PdfStream stream && stream["Subtype"] is PdfName);
    }

    // Tools add small shared streams around the content of every page: they hold nothing that was removed.
    [Fact]
    public void A_content_part_shared_by_pages_is_reported_only_when_it_held_what_was_removed()
    {
        var source = TwoPages("q", "q", FontOnly, [Raw("", SecretText + " Q"), Raw("", Public + " Q")])
            .Replacing("/Contents 5 0 R", "/Contents [5 0 R 8 0 R]").Replacing("/Contents 6 0 R", "/Contents [5 0 R 9 0 R]");

        AssertGone(source, Redact(source));
    }

    [Fact]
    public void A_field_value_another_widget_still_shows_is_reported()
    {
        var source = TwoPages(Public, Public, FontOnly,
            [
                "<< /FT /Tx /T (name) /V (TOPSECRET) /Kids [9 0 R 10 0 R] >>",
                Annotation("Widget", InArea, "/Parent 8 0 R /AP << /N 11 0 R >>"),
                Annotation("Widget", InArea, "/Parent 8 0 R /AP << /N 11 0 R >>"),
                SecretForm(),
            ],
            page1: "/Annots [9 0 R]", page2: "/Annots [10 0 R]");

        var result = Redact(source);

        Assert.Equal(Pixels(source, 2), Pixels(result.Pdf, 2));
        Assert.Contains(result.GapDetails, g => g.Code == StillDrawn);
        Assert.Contains(result.GapDetails, g => g.Code == TextRemains);
    }

    [Theory]
    [InlineData("/Contents (About TOPSECRET)")]
    [InlineData("/A << /S /URI /URI (https://example.org/topsecret) >>")]
    [InlineData("/A << /S /JavaScript /JS 9 0 R >>")]
    [InlineData("/AP << /N 10 0 R >>")]
    public void The_removed_text_left_in_an_annotation_outside_the_area_is_reported(string entry)
    {
        var source = TwoPages(SecretText, Public, FontOnly, [Annotation("Link", Outside, entry), Raw("", "app.alert('TOPSECRET')"), SecretForm()], page2: "/Annots [8 0 R]");

        var result = Redact(source);

        Assert.Contains(result.GapDetails, g => g.Code == TextRemains);
    }

    [Fact]
    public void A_note_whose_popup_lay_under_the_area_is_reported()
    {
        var source = TwoPages(Public, Public, FontOnly,
            [Annotation("Text", Outside, "/Contents (TOPSECRET) /Popup 9 0 R"), Annotation("Popup", InArea, "/Parent 8 0 R")], page1: "/Annots [8 0 R 9 0 R]");

        var result = Redact(source);

        Assert.Equal(1, result.RemovedAnnotations);
        Assert.Contains(result.GapDetails, g => g.Code == TextRemains);
    }

    [Fact]
    public void Information_and_metadata_that_carry_the_removed_text_are_dropped_and_reported()
    {
        const string head = "/Type /Metadata /Subtype /XML";
        var source = TwoPages(SecretText, Public, FontOnly,
            [
                Raw(head, "<x:xmpmeta xmlns:x='adobe:ns:meta/'><t a='File topsecret'/></x:xmpmeta>"),
                Raw(head, "<x:xmpmeta xmlns:x='adobe:ns:meta/'><t>Harmless</t></x:xmpmeta>"),
                "<< /Title (File TopSecret, 2026) /Author (Clerk) >>",
            ],
            page1: "/Metadata 8 0 R", page2: "/Metadata 9 0 R").Replacing("/Root 1 0 R", "/Root 1 0 R /Info 10 0 R");

        var result = Redact(source);

        AssertGone(source, result);
        Assert.Contains(result.GapDetails, g => g.Code == MetadataRemoved);
        var information = PdfDocument.Open(result.Pdf).Information;
        Assert.Equal((null, "Clerk"), (information.Title, information.Author));
        Assert.NotEmpty(PdfLeakScan.Find(result.Pdf, "Harmless"));
    }

    [Fact]
    public void A_file_attached_outside_the_area_is_kept_and_reported()
    {
        var source = TwoPages(SecretText, Public, FontOnly,
            [Annotation("FileAttachment", Outside, "/FS << /Type /Filespec /F (a.bin) /EF << /F 9 0 R >> >>"), Raw("/Type /EmbeddedFile", "payload")], page2: "/Annots [8 0 R]");

        var result = Redact(source);

        Assert.NotEmpty(PdfLeakScan.Find(result.Pdf, "payload"));
        Assert.Contains(result.GapDetails, g => g.Code == EmbeddedKept);
        Assert.DoesNotContain(Redact(TwoPages(SecretText, Public, FontOnly, [])).GapDetails, g => g.Code == EmbeddedKept);
    }

    // The text asked for is what must go: where no letter of a page shows it, it is still looked for in the rest.
    [Fact]
    public void Redacting_a_text_drops_it_from_the_information_and_reports_it_in_annotations()
    {
        var source = TwoPages(Public, Public, FontOnly, [Annotation("Text", Outside, "/Contents (TOPSECRET)"), "<< /Title (TOPSECRET) >>"], page2: "/Annots [8 0 R]")
            .Replacing("/Root 1 0 R", "/Root 1 0 R /Info 9 0 R");

        var byText = PdfRedactor.RedactText(PdfDocument.Open(source), Secret);
        var byPattern = PdfRedactor.RedactText(PdfDocument.Open(source), new System.Text.RegularExpressions.Regex("TOP[A-Z]+", System.Text.RegularExpressions.RegexOptions.None, TimeSpan.FromSeconds(1)));

        foreach (var result in new[] { byText, byPattern })
        {
            Assert.Null(PdfDocument.Open(result.Pdf).Information.Title);
            Assert.Contains(result.GapDetails, g => g.Code == TextRemains);
            Assert.Contains(result.GapDetails, g => g.Code == MetadataRemoved);
        }
    }

    [Fact]
    public void A_text_that_runs_over_two_lines_is_reported_when_it_is_asked_for()
    {
        var source = TwoPages("BT /F1 12 Tf 10 100 Td (Jean) Tj 0 -20 Td (Dupont) Tj ET", Public, FontOnly, []);

        var result = PdfRedactor.RedactText(PdfDocument.Open(source), "Jean Dupont");

        Assert.Equal(0, result.RemovedGlyphs);
        Assert.Contains(result.GapDetails, g => g.Code == TextRemains);
    }

    // Text a form clips away is still read and found: it is removed like the rest, whatever else the form draws.
    [Fact]
    public void Text_clipped_away_by_the_bbox_of_its_form_is_removed_when_it_is_found()
    {
        var source = TwoPages(Public + "/X1 Do", Public, WithForm,
            [Raw("/Type /XObject /Subtype /Form /BBox [100 100 200 200] " + OwnFont, "/None 12 Tf (?) Tj 0 0 200 40 re f " + SecretText)]);

        var result = PdfRedactor.RedactText(PdfDocument.Open(source), Secret);

        AssertGone(source, result);
        Assert.Equal(Secret, result.RemovedText);
        Assert.Empty(result.Gaps);
    }

    [Fact]
    public void An_ordinary_document_keeps_its_resources_and_has_no_gap()
    {
        var source = TwoPages(SecretText + "\n/X1 Do", Public + "/X1 Do", WithForm,
            [Raw(FormHead + OwnFont, "BT /F1 12 Tf 10 180 Td (Letterhead) Tj ET"), Annotation("Link", Outside, "/A << /S /URI /URI (https://example.org) >>")], page1: "/Annots [9 0 R]");

        var result = Redact(source);

        AssertGone(source, result);
        Assert.Empty(result.Gaps);
        Assert.Contains("Letterhead", PdfDocument.Open(result.Pdf).GetPage(1).Text, StringComparison.Ordinal);
        Assert.Equal(Pixels(source, 2), Pixels(result.Pdf, 2));
    }

    [Fact]
    public void An_unreadable_part_of_a_redacted_page_is_left_out_and_reported()
    {
        var source = TwoPages(SecretText, Public, FontOnly, [Raw("/Filter /FlateDecode", "not a deflate stream")]).Replacing("/Contents 5 0 R", "/Contents [5 0 R 8 0 R]");

        var result = Redact(source);

        Assert.Equal([], PdfLeakScan.Find(result.Pdf, Secret));
        Assert.Contains(result.GapDetails, g => g.Code == "RedactUnreadableContentLeftOut");
    }

    [Theory]
    [InlineData("/AP << /N 9 0 R >>", FontOnly)]
    [InlineData("/A << /S /JavaScript /JS 9 0 R >>", FontOnly)]
    [InlineData("", "<< /Font << /F1 7 0 R /F2 10 0 R >> >>")]
    public void What_cannot_be_read_outside_the_areas_is_reported(string entry, string resources)
    {
        var source = TwoPages(SecretText, "BT /F1 12 Tf 10 100 Td (Public) Tj ET " + (resources == FontOnly ? "" : "BT /F2 9 Tf 10 50 Td (x) Tj ET"), resources,
            [Annotation("Link", Outside, entry), Raw(FormHead + "/Filter /FlateDecode", "not a deflate stream"), "<< /Type /Font /Subtype /Type1 /BaseFont /Courier /ToUnicode 9 0 R >>"], page2: "/Annots [8 0 R]");

        var result = Redact(source);

        Assert.Equal(["RedactUnreadableContentKept"], result.GapDetails.Select(g => g.Code));
    }

    [Theory]
    [InlineData("<x a='TOPSECRET'/>", true)]
    [InlineData("not xml, TOPSECRET", true)]
    [InlineData("<x>Public</x>", false)]
    public void Metadata_is_dropped_only_when_it_carries_the_removed_text(string packet, bool dropped)
    {
        var source = TwoPages(SecretText, Public, FontOnly, [Raw("/Type /Metadata /Subtype /XML", packet)], page2: "/Metadata 8 0 R");

        var result = Redact(source);

        Assert.Equal(dropped, result.GapDetails.Any(g => g.Code == "RedactMetadataRemoved"));
        Assert.Equal(!dropped, Encoding.Latin1.GetString(result.Pdf).Contains(packet, StringComparison.Ordinal));
    }

    [Fact]
    public void Metadata_removal_reaches_the_metadata_of_forms_and_images()
    {
        var source = TwoPages(Public + "/X1 Do", Public, WithForm, [SecretForm("/Metadata 9 0 R"), Raw("/Type /Metadata /Subtype /XML", "<x>METASECRET</x>")]);

        var result = PdfRedactor.Redact(PdfDocument.Open(source), [], new PdfRedactionOptions { RemoveMetadata = true });

        Assert.Equal([], PdfLeakScan.Find(result.Pdf, "METASECRET"));
        Assert.NotEmpty(PdfLeakScan.Find(result.Pdf, Secret));
    }
}
