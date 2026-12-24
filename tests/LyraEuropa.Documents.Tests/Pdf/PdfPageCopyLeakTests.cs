// SPDX-License-Identifier: EUPL-1.2
using LyraEuropa.Documents.Pdf;
using LyraEuropa.Documents.Pdf.Editing;
using LyraEuropa.Documents.Pdf.Forms;
using LyraEuropa.Documents.Pdf.Objects;
using LyraEuropa.Documents.Pdf.Reading;
using LyraEuropa.Documents.Pdf.Rendering;
using LyraEuropa.Documents.Pdf.Text;
using LyraEuropa.Documents.Pdf.Writing;
using static LyraEuropa.Documents.Tests.Pdf.RedactionPdf;

namespace LyraEuropa.Documents.Tests.Pdf;

/// <summary>A file made of some pages of a document holds nothing of the pages left out: the first page of each document here
/// stays, the second one, or what describes the whole document, holds the secret.</summary>
public sealed class PdfPageCopyLeakTests
{
    private const string Widget = "/Type /Annot /Subtype /Widget /F 4 /Rect [10 100 90 120] ";
    private const string Marked = "BT /F1 12 Tf 2 4 Td (Kept) Tj ET";
    private const string Fields = "/AcroForm << /Fields [8 0 R] /XFA (TOPSECRET) /CO [10 0 R] /DR << /XObject << /Gone 10 0 R >> /Font << /F1 7 0 R /Gone << /Type /Font /BaseFont /TOPSECRET >> >> >> >>";
    private const string Shared = "/Annots [9 0 R]";
    private const string Removed = "/Annots [10 0 R]";

    private static string Form(string dictionary = "") => "/Type /XObject /Subtype /Form /BBox [0 0 80 20] /Resources << /Font << /F1 7 0 R >> >> " + dictionary;

    private static byte[] KeptLook => Raw(Form(), Marked);

    private static byte[] SecretLook => Raw(Form(), "BT /F1 12 Tf 2 4 Td (TOPSECRET) Tj ET");

    private static byte[] Image(string pixels = "TOPSECRETpublicrow", string extra = "") =>
        Raw("/Type /XObject /Subtype /Image /Width 9 /Height 2 /ColorSpace /DeviceGray /BitsPerComponent 8 " + extra, pixels);

    // The same resources for both pages, inherited from the page tree or not.
    private static byte[] Drawn(string first, string second, string resources, params object[] extra) => TwoPages(Public + first, second, resources, extra);

    // A note or a widget on each page (9 on the first, 10 on the second), object 8 being the field above them if any.
    private static byte[] Noted(string field, string kept, string removed, string catalog, params object[] extra) =>
        TwoPages(Public, "0 g", FontOnly, [field, kept, removed, .. extra], page1: Shared, page2: Removed, catalog: catalog);

    private static readonly Dictionary<string, Func<byte[]>> Documents = new()
    {
        ["fields under one root"] = () => Noted("<< /T (root) /FT /Tx /Kids [9 0 R 10 0 R] >>",
            $"<< {Widget} /T (kept) /V (Kept) /Parent 8 0 R /P 3 0 R /AP << /N 11 0 R >> >>", $"<< {Widget} /T (gone) /V (TOPSECRET) /Parent 8 0 R /P 4 0 R /AP << /N 12 0 R >> >>", Fields, KeptLook, SecretLook),
        ["name of a field"] = () => Noted("<< /T (root) /FT /Tx /Kids [9 0 R 10 0 R] >>", $"<< {Widget} /T (kept) /Parent 8 0 R >>", $"<< {Widget} /T (TOPSECRET) /Parent 8 0 R >>", Fields),
        ["appearance of a shared field"] = () => Noted("<< /T (root) /FT /Tx /V (Kept) /Kids [9 0 R 10 0 R] >>",
            $"<< {Widget} /Parent 8 0 R /AP << /N 11 0 R >> >>", $"<< {Widget} /Parent 8 0 R /AP << /N 12 0 R >> >>", Fields, KeptLook, SecretLook),
        ["group of fields on the other page"] = () => Noted("<< /T (root) /FT /Tx /Kids [9 0 R 11 0 R] >>",
            $"<< {Widget} /T (kept) /Parent 8 0 R >>", $"<< {Widget} /Parent 11 0 R >>", Fields, "<< /T (group) /V (TOPSECRET) /Parent 8 0 R /Kids [10 0 R] >>"),
        ["fields the form does not list"] = () => Noted("<< /T (root) /FT /Tx /Kids [9 0 R 10 0 R] >>", $"<< {Widget} /T (kept) /Parent 8 0 R >>", $"<< {Widget} /T (gone) /V (TOPSECRET) /Parent 8 0 R >>", ""),
        ["field shown on no page"] = () => Noted("<< /T (root) /FT /Tx /Kids [9 0 R 10 0 R << /T (none) /V (TOPSECRET) >>] >>", $"<< {Widget} /T (kept) /Parent 8 0 R >>", $"<< {Widget} /T (gone) /Parent 8 0 R >>", Fields),
        ["fields an action names"] = () => Noted("<< /T (gone) /FT /Tx /V (TOPSECRET) /Kids [10 0 R] >>",
            Annotation("Link", "10 100 90 120", "/A << /S /SubmitForm /F (x) /Fields [8 0 R 10 0 R] /Next << /S /Hide /T 10 0 R >> >>"), $"<< {Widget} /Parent 8 0 R /AP << /N 11 0 R >> >>", Fields, SecretLook),
        ["note answered"] = () => Noted("null", Annotation("Text", "10 100 30 120", "/Contents (Kept) /IRT 10 0 R /Popup 11 0 R"), Annotation("Text", "10 100 30 120", "/Contents (TOPSECRET)"), "",
            Annotation("Popup", "10 100 30 120", "/Parent 10 0 R")),
        ["structure element of a link"] = () => Noted("<< /Type /StructTreeRoot /K 11 0 R >>", Annotation("Link", "10 100 90 120", "/A << /S /GoTo /D [3 0 R /Fit] /SD [12 0 R /Fit] >>"), Annotation("Text", "1 1 9 9", ""),
            "/StructTreeRoot 8 0 R", "<< /S /Document /P 8 0 R /K [12 0 R 13 0 R] >>", "<< /S /P /P 11 0 R /Pg 3 0 R >>", "<< /S /P /P 11 0 R /Pg 4 0 R /ActualText (TOPSECRET) >>"),
        ["article thread of an action"] = () => Noted("<< /I << /Title (TOPSECRET) >> /F 11 0 R >>", Annotation("Link", "10 100 90 120", "/A << /S /Thread /D 8 0 R >>"), Annotation("Text", "1 1 9 9", ""), "/Threads [8 0 R]",
            "<< /T 8 0 R /N 11 0 R /V 11 0 R /P 4 0 R /R [0 0 9 9] >>"),
        ["document a signature names"] = () => Noted("<< /T (root) /FT /Sig /V 11 0 R /Kids [9 0 R] >>", $"<< {Widget} /Parent 8 0 R >>", Annotation("Text", "1 1 9 9", ""),
            Fields + " /Names << /EmbeddedFiles << /Names [(a) 12 0 R] >> >> /Outlines << /First 13 0 R >>",
            "<< /Type /Sig /Filter /Adobe.PPKLite /Reference [<< /Type /SigRef /TransformMethod /DocMDP /Data 1 0 R >>] >>", "<< /Type /Filespec /F (TOPSECRET.txt) >>", "<< /Title (TOPSECRET) >>"),
        ["file attached to the other page"] = () => Noted("null", Annotation("Text", "10 100 30 120", ""), Annotation("FileAttachment", "10 100 30 120", "/FS << /F (a) /EF << /F 11 0 R >> >>"), "", Raw("/Type /EmbeddedFile", "TOPSECRET")),
        ["page without a type a link leads to"] = () => TwoPages(Public, SecretText, FontOnly, [Annotation("Link", "1 1 9 9", "/Dest [4 0 R /Fit]")], page1: "/Annots [8 0 R]").Replacing("4 0 obj\n<< /Type /Page ", "4 0 obj\n<< "),
        ["page tree without a type"] = () => TwoPages(Public, SecretText, FontOnly, [Annotation("Link", "1 1 9 9", "/Dest [2 0 R /Fit]")], page1: "/Annots [8 0 R]").Replacing("/Type /Pages ", "").Replacing("4 0 obj\n<< /Type /Page ", "4 0 obj\n<< "),
        ["private data of the page"] = () => TwoPages(Public, "0 g", FontOnly, [Raw("", "TOPSECRET")], page1: "/XX_Pages [8 0 R]"),
        ["document parts"] = () => TwoPages(Public, "0 g", FontOnly, ["<< /Type /DPart /Parent 9 0 R /Start 3 0 R >>", "<< /DParts [[8 0 R 10 0 R]] >>", "<< /DPM << /Name (TOPSECRET) >> /Parent 9 0 R >>"], page1: "/DPart 8 0 R", catalog: "/DPartRoot 9 0 R"),
        ["metadata of the document"] = () => TwoPages(Public, "0 g", FontOnly, [Raw("/Type /Metadata /Subtype /XML", "<x>TOPSECRET</x>")], page1: "/Metadata 8 0 R", catalog: "/Metadata 8 0 R"),
        ["private data of a form"] = () => Drawn("/X1 Do", "0 g", WithForm, Raw(Form("/PieceInfo << /App << /Private 9 0 R >> >>"), Marked), Raw("", "TOPSECRET")),
        ["image"] = () => Drawn("", DrawImage, WithForm, Image()),
        ["image inherited from the page tree"] = () => TwoPages(Public, DrawImage, WithForm, [Image()], inherited: true),
        ["image each page names"] = () => Drawn("q 50 0 0 50 100 100 cm /X2 Do Q", DrawImage, "<< /Font << /F1 7 0 R >> /XObject << /X1 8 0 R /X2 9 0 R >> >>", Image(), Image("abcdefghiabcdefghi")),
        ["image one page names, the category shared"] = () => TwoPages(Public, "0 g", "", [Image(), "<< /X1 8 0 R >>"], page1: "<< /Font << /F1 7 0 R >> /XObject 9 0 R >>", page2: "<< /XObject 9 0 R >>"),
        ["image nobody draws"] = () => Drawn("", "0 g", WithForm, Image()),
        ["form"] = () => Drawn("", "/X1 Do", WithForm, SecretForm()),
        ["pattern"] = () => Drawn("", FillPattern, "<< /Font << /F1 7 0 R >> /Pattern << /P1 8 0 R >> >>", Raw(TilingHead + OwnFont, "BT /F1 12 Tf 5 5 Td (TOPSECRET) Tj ET")),
        ["soft mask"] = () => Drawn("", "/G1 gs", "<< /Font << /F1 7 0 R >> /ExtGState << /G1 << /SMask << /S /Luminosity /G 8 0 R >> >> >> >>", Raw(FormHead + OwnFont + MaskGroup, SecretText)),
        ["font"] = () => Drawn("", "BT /F2 9 Tf (a) Tj ET", "<< /Font << /F1 7 0 R /F2 8 0 R >> >>", "<< /Type /Font /Subtype /Type1 /BaseFont /TOPSECRET+Font >>"),
        ["properties"] = () => Drawn("", "/Span /M1 BDC EMC", "<< /Font << /F1 7 0 R >> /Properties << /M1 << /ActualText (TOPSECRET) >> >> >>"),
        ["palette"] = () => Drawn("", "/C1 cs 0 sc 0 0 9 9 re f", "<< /Font << /F1 7 0 R >> /ColorSpace << /C1 [/Indexed /DeviceRGB 2 (TOPSECRET)] >> >>"),
        ["shading"] = () => Drawn("", "/S1 sh", "<< /Font << /F1 7 0 R >> /Shading << /S1 8 0 R >> >>", Raw("/ShadingType 4 /ColorSpace /DeviceGray /BitsPerCoordinate 8 /BitsPerComponent 8 /BitsPerFlag 8 /Decode [0 1 0 1 0 1]", "TOPSECRET123")),
        ["private entry of the resources"] = () => Drawn("", "0 g", "<< /Font << /F1 7 0 R >> /XX 8 0 R >>", Raw("", "TOPSECRET")),
        ["glyph of a font both pages use"] = () => Drawn("BT /T3 20 Tf 20 60 Td (b) Tj ET", "BT /T3 20 Tf (a) Tj ET", "<< /Font << /F1 7 0 R /T3 10 0 R >> >>",
            Raw("", GlyphOfText), Raw("", "1000 0 0 0 700 700 d1 0 0 700 700 re f"),
            Type3("8 0 R").Replace("/CharProcs <<", "/CharProcs << /b 9 0 R", StringComparison.Ordinal).Replace("[97 /a]", "[97 /a /b]", StringComparison.Ordinal).Replace("/LastChar 97 /Widths [1000]", "/LastChar 98 /Widths [1000 1000]", StringComparison.Ordinal)),
        ["resources a form of the page shares"] = () => Drawn("/X1 Do", "/X2 Do", "<< /Font << /F1 7 0 R >> /XObject << /X1 8 0 R /X2 9 0 R >> >>",
            Raw(FormHead + "/Resources 10 0 R", "BT /F1 12 Tf 10 60 Td (Inner) Tj ET"), Image(), "<< /Font << /F1 7 0 R >> /XObject << /X2 9 0 R >> >>"),
        ["image of a name a form has in its own resources"] = () => Drawn("/X1 Do", DrawImage.Replace("X1", "X2", StringComparison.Ordinal), "<< /Font << /F1 7 0 R >> /XObject << /X1 8 0 R /X2 9 0 R >> >>",
            Raw(FormHead + "/Resources << /XObject << /X2 10 0 R >> >>", "q 60 0 0 60 20 20 cm /X2 Do Q"), Image(), Image("abcdefghiabcdefghi")),
        ["image beside one a form without resources draws"] = () => Drawn("/X1 Do", DrawImage.Replace("X1", "X2", StringComparison.Ordinal), "<< /Font << /F1 7 0 R >> /XObject << /X1 8 0 R /X2 9 0 R /X3 10 0 R >> >>",
            Raw(FormHead + "/Resources << >>", "q 60 0 0 60 20 20 cm /X3 Do Q"), Image(), Image("abcdefghiabcdefghi")),
        ["resources a field writes with"] = () => Noted("<< /T (root) /FT /Tx /Kids [9 0 R 10 0 R] >>", $"<< {Widget} /T (kept) /V (Kept) /DA (/F1 9 Tf) /DR 11 0 R /Parent 8 0 R >>",
            $"<< {Widget} /T (gone) /Parent 8 0 R >>", "/AcroForm << /Fields [8 0 R] /DR 11 0 R >>", "<< /Font << /F1 7 0 R >> /XObject << /X2 12 0 R >> >>", Image()),
        ["resources an appearance shares"] = () => TwoPages(Public, "/X2 Do", "<< /XObject << /X2 9 0 R >> /Font << /F1 7 0 R >> >>",
            [Annotation("Stamp", "10 60 90 80", "/AP << /N 10 0 R >>"), Image(), Raw("/Type /XObject /Subtype /Form /BBox [0 0 80 20] /Resources 11 0 R", Marked), "<< /Font << /F1 7 0 R >> /XObject << /X2 9 0 R >> >>"], page1: "/Annots [8 0 R]"),
    };

    public static TheoryData<string> Names => [.. Documents.Keys];

    [Theory]
    [MemberData(nameof(Names))]
    public void The_pages_left_out_leave_nothing_in_the_file(string name) => AssertOnlyFirst(Documents[name]());

    // Object streams, encryption and older revisions change how the source is stored, not what the result holds.
    [Theory]
    [MemberData(nameof(Names))]
    public void Nor_do_they_from_an_encrypted_file(string name)
    {
        var plain = PdfDocument.Open(Documents[name]()).Store;
        var table = new PdfObjectTable();
        foreach (var number in plain.ObjectNumbers)
        {
            table.Add(plain.Resolve(new PdfReference(number, 0)) ?? PdfNull.Instance);
        }

        using var output = new MemoryStream();
        table.Write(output, (PdfReference)plain.Trailer["Root"]!, null, encryptor: PdfEncryptor.Create(new PdfEncryption("open", "own")));

        AssertOnlyFirst(output.ToArray(), "open");
    }

    [Theory]
    [MemberData(nameof(Names))]
    public void Nor_do_they_from_object_streams(string name)
    {
        var source = PdfCompressor.Compress(PdfDocument.Open(Documents[name]()));

        AssertOnlyFirst(source, isSecretKnown: false);
    }

    [Fact]
    public void An_older_revision_of_the_kept_page_does_not_survive()
    {
        var first = TwoPages(SecretText, SecretText, FontOnly, []);
        var update = RawPdf.Ascii("5 0 obj\n");
        var start = first.Length;
        var replaced = Raw("", Public);
        byte[] body = [.. first, .. update, .. replaced, .. RawPdf.Ascii("\nendobj\n")];
        var previous = System.Text.Encoding.Latin1.GetString(first).Split("startxref\n")[1].Split('\n')[0];
        byte[] source = [.. body, .. RawPdf.Ascii($"xref\n5 1\n{start:D10} 00000 n \ntrailer\n<< /Size 8 /Root 1 0 R /Prev {previous} >>\nstartxref\n{body.Length}\n%%EOF\n")];
        Assert.Equal("Public", PdfDocument.Open(source).GetPage(1).Text.Trim());

        AssertOnlyFirst(source);
    }

    [Fact]
    public void A_page_taken_twice_leads_to_the_pages_kept_and_to_nothing_else()
    {
        const string resources = "/Resources << /Font << /F1 5 0 R >> /XObject << /X1 6 0 R >> >>";
        string Page(int content, string extra = "") => $"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 200 200] /Contents {content} 0 R {resources} {extra} >>";
        var source = RawPdf.Objects("<< /Type /Catalog /Pages 2 0 R >>", "<< /Type /Pages /Kids [3 0 R 4 0 R 9 0 R] /Count 3 >>", Page(7, "/Annots [10 0 R]"), Page(8), Helvetica, Image(),
            Raw("", Public), Raw("", "BT /F1 12 Tf 10 20 Td (Second) Tj ET"), Page(11), Annotation("Link", "1 1 9 9", "/Dest [4 0 R /Fit]"), Raw("", DrawImage));

        var result = PdfDocument.Open(PdfEditor.ExtractPages(PdfDocument.Open(source), [1, 1, 2]));

        Assert.Equal([], PdfLeakScan.Find(PdfEditor.ExtractPages(PdfDocument.Open(source), [1, 1, 2]), Secret));
        Assert.Equal(["Public", "Public", "Second"], result.Pages.Select(p => p.Text.Trim()));
        Assert.All(result.Pages.Take(2), p => Assert.Equal(result.GetPage(3).Reference, Target(result.Store, p)));
        Assert.Equal(3, result.Store.ObjectNumbers.Count(n => result.Store.Resolve(new PdfReference(n, 0)) is PdfDictionary d && d["Type"] is PdfName { Value: "Page" }));

        static PdfObject Target(PdfObjectStore store, PdfPage page) =>
            store.Get<PdfArray>((PdfDictionary)store.Resolve(store.Get<PdfArray>(page.Dictionary, "Annots")![0])!, "Dest")![0];
    }

    [Fact]
    public void A_field_shown_on_a_page_kept_and_on_another_keeps_its_name_value_and_look()
    {
        var source = Noted("<< /T (root) /FT /Tx /V (Kept) /DA (/F1 9 Tf) /Kids [9 0 R 10 0 R] >>", $"<< {Widget} /Parent 8 0 R /AP << /N 11 0 R >> >>", $"<< {Widget} /Parent 8 0 R /AP << /N 12 0 R >> >>", Fields, KeptLook, SecretLook);

        foreach (var (kept, look) in new[] { (1, "Kept"), (2, Secret) })
        {
            var result = PdfDocument.Open(PdfEditor.ExtractPages(PdfDocument.Open(source), [kept]));
            var store = result.Store;
            var reference = store.Get<PdfArray>(result.GetPage(1).Dictionary, "Annots")![0];
            var widget = (PdfDictionary)store.Resolve(reference)!;
            var field = store.Get<PdfDictionary>(widget, "Parent")!;
            Assert.Equal(("root", "Kept", "Tx"), (((PdfString)field["T"]!).ToText(), ((PdfString)field["V"]!).ToText(), ((PdfName)field["FT"]!).Value));
            Assert.Equal([reference], store.Get<PdfArray>(field, "Kids")!.Items);
            Assert.Equal(("root", "Kept", 1), Assert.Single(PdfForm.Read(result)) is var read ? (read.Name, read.Value, Assert.Single(read.Widgets).PageNumber) : default);
            Assert.Contains(look, string.Concat(TextExtractor.Extract(store, (PdfStream)store.Get(store.Get<PdfDictionary>(widget, "AP"), "N")!).Letters.Select(l => l.Value)));
        }
    }

    [Fact]
    public void A_field_of_a_page_kept_can_still_be_filled()
    {
        var source = Noted("<< /T (root) /FT /Tx /DA (/F1 9 Tf 0 g) /Kids [9 0 R 10 0 R] >>", $"<< {Widget} /T (kept) /V (Kept) /Parent 8 0 R >>", $"<< {Widget} /T (gone) /V (TOPSECRET) /Parent 8 0 R >>", Fields);

        var filled = PdfForm.Fill(PdfEditor.ExtractPages(PdfDocument.Open(source), [1, 1]), [new PdfFieldValue("root.kept", "Written")]);

        Assert.Contains(PdfForm.Read(PdfDocument.Open(filled)), f => f is { Name: "root.kept", Value: "Written" });
        Assert.DoesNotContain(PdfForm.Read(PdfDocument.Open(filled)), f => f.Name == "root.gone");
        Assert.Equal([], PdfLeakScan.Find(filled, Secret));
    }

    // What the page reaches stays, however far: the drawing is compared pixel by pixel, and each shows something.
    public static TheoryData<string, string, object[]> Kept => new()
    {
        { "/X1 Do", "/XObject << /X1 8 0 R >>", [Raw(FormHead, "0 0 1 rg 20 20 50 50 re f")] },
        { "/X1 Do", "/XObject << /X1 9 0 R /X2 10 0 R >> /ColorSpace << /C1 /C2 /C2 [/Separation /Ink /DeviceRGB 11 0 R] >>", ["null", Raw(FormHead, "q 60 0 0 60 20 20 cm /X2 Do Q /C1 cs 1 sc 100 20 20 20 re f"), Image("abcdefghiabcdefghi"), "<< /FunctionType 2 /Domain [0 1] /C0 [1 1 1] /C1 [1 0 0] /N 1 >>"] },
        { "/Pattern cs /P1 scn 20 20 90 90 re f", "/Pattern << /P1 9 0 R >> /XObject << /X2 10 0 R >>", ["null", Raw(TilingHead, "q 60 0 0 30 0 0 cm /X2 Do Q"), Image("abcdefghiabcdefghi")] },
        { "/G1 gs 1 0 0 rg 0 0 200 200 re f", "/ExtGState << /G1 << /SMask << /S /Luminosity /G 9 0 R >> >> >> /XObject << /X2 10 0 R >>", ["null", Raw(FormHead + MaskGroup, "q 60 0 0 60 20 20 cm /X2 Do Q"), Image("abcdefghiabcdefghi")] },
        { "BT /T3 40 Tf 20 20 Td /X3 Do ET", "/Font << /T3 9 0 R >> /XObject << /X2 11 0 R /X3 12 0 R >>",
            ["null", Type3("10 0 R").Replace("/Resources << /Font << /F1 7 0 R >> >>", "", StringComparison.Ordinal), Raw("", "1000 0 d0 q 900 0 0 900 0 0 cm /X2 Do Q"), Image("abcdefghiabcdefghi"), Raw(FormHead, "BT 20 20 Td (a) Tj ET")] },
        { "BT /T3 40 Tf 20 20 Td (A) Tj ET", "/Font << /T3 9 0 R >>", ["null", Type3("10 0 R").Replace("/CharProcs << /a", "/CharProcs << /A", StringComparison.Ordinal).Replace("/Encoding << /Type /Encoding /Differences [97 /a] >>", "/Encoding /WinAnsiEncoding", StringComparison.Ordinal), Raw("", "1000 0 d0 0 0 900 900 re f")] },
        { "0 1 0 1 k 20 20 50 50 re f 0 g q 60 0 0 60 100 100 cm BI /W 1 /H 1 /BPC 8 /CS /C1 ID a EI Q", "/ColorSpace << /C1 [/Indexed /DeviceRGB 1 <FF000000FF00>] >>", [] },
        { "/S1 sh", "/Shading << /S1 << /ShadingType 2 /ColorSpace /C1 /Coords [0 0 200 0] /Function << /FunctionType 2 /Domain [0 1] /C0 [1 0 0] /C1 [0 0 1] /N 1 >> >> >> /ColorSpace << /C1 /DeviceRGB >>", [] },
    };

    [Theory]
    [MemberData(nameof(Kept))]
    public void A_page_kept_is_drawn_as_before(string content, string resources, object[] extra)
    {
        var source = TwoPages(content, "0 g", "<< " + resources + " >>", extra);
        var before = Render(source);

        var after = PdfEditor.ExtractPages(PdfDocument.Open(source), [1]);

        Assert.Contains(before, b => b != 255);
        Assert.Equal(before, Render(after));
        Assert.Equal(PdfDocument.Open(source).GetPage(1).Text, PdfDocument.Open(after).GetPage(1).Text);
    }

    // Some viewers take the font of a graphics state; the page is not drawn with it here.
    [Theory]
    [InlineData("BT /G1 gs 20 20 Td (a) Tj ET")]
    [InlineData("/G1 gs /X1 Do")]
    public void The_glyphs_shown_with_the_font_of_a_graphics_state_stay(string content)
    {
        var source = TwoPages(content, "0 g", "<< /ExtGState << /G1 << /Font [9 0 R 40] >> >> /XObject << /X1 8 0 R >> >>",
            [Raw(FormHead, "BT 20 20 Td (a) Tj ET"), Type3("10 0 R").Replace("/CharProcs <<", "/CharProcs << /b 11 0 R", StringComparison.Ordinal), Raw("", "1000 0 d0 0 0 900 900 re f"), Raw("", "1000 0 d0 1 1 800 800 re f")]);

        var result = PdfEditor.ExtractPages(PdfDocument.Open(source), [1]);

        Assert.NotEmpty(PdfLeakScan.Find(result, "0 0 900 900 re f"));
        Assert.Equal([], PdfLeakScan.Find(result, "1 1 800 800 re f"));
    }

    [Fact]
    public void A_content_that_cannot_be_read_to_its_end_keeps_its_resources()
    {
        var damaged = Deflated(Public + "/X1 Do")[..^12];
        var source = RawPdf.Objects("<< /Type /Catalog /Pages 2 0 R >>", "<< /Type /Pages /Kids [3 0 R 4 0 R] /Count 2 >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 200 200] /Contents 5 0 R /Resources 6 0 R >>", "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 200 200] /Resources 6 0 R >>",
            RawPdf.Stream("/Filter /FlateDecode", damaged), "<< /Font << /F1 7 0 R >> /XObject << /X1 8 0 R >> >>", Helvetica, Image("abcdefghiabcdefghi"));

        Assert.NotEmpty(PdfLeakScan.Find(PdfEditor.ExtractPages(PdfDocument.Open(source), [1]), "abcdefghi"));
    }

    // Reads the first page alone through every way to leave the second out.
    private static void AssertOnlyFirst(byte[] source, string? password = null, bool isSecretKnown = true)
    {
        PdfDocument Open() => PdfDocument.Open(source, password);
        if (password is null && isSecretKnown)
        {
            Assert.NotEmpty(PdfLeakScan.Find(source, Secret));
        }

        byte[][] results = [PdfEditor.ExtractPages(Open(), [1]), PdfEditor.RemovePages(Open(), [2]), PdfEditor.Split(Open())[0], PdfEditor.SplitByRanges(Open(), "1", "2")[0]];

        var before = PdfRenderer.Render(Open().GetPage(1), new PdfRenderOptions { Dpi = 72 }, TestContext.Current.CancellationToken).Image.Pixels;
        Assert.All(results, result =>
        {
            Assert.Equal([], PdfLeakScan.Find(result, Secret));
            Assert.Equal(1, PdfDocument.Open(result).PageCount);
            Assert.Equal(before, Render(result));
        });
    }

    private static byte[] Render(byte[] pdf) => RenderedPixels.RenderFirstPage(pdf).Pixels;
}
