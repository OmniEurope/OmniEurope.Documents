// SPDX-License-Identifier: EUPL-1.2
using LyraEuropa.Documents.Pdf;
using LyraEuropa.Documents.Pdf.Editing;
using LyraEuropa.Documents.Pdf.Objects;
using LyraEuropa.Documents.Pdf.Reading;
using LyraEuropa.Documents.Pdf.Text;
using static LyraEuropa.Documents.Tests.Pdf.RedactionPdf;

namespace LyraEuropa.Documents.Tests.Pdf;

/// <summary>A page copied keeps what any viewer may draw it with, this library or another: the file itself is read, not only
/// what this library draws. In each document the first page needs the image /X2 and nobody but the second one the secret /X3.</summary>
public sealed class PdfPageCopyResourceTests
{
    private const string Needed = "abcdefghi";
    private const string DrawsNeeded = "q 60 0 0 60 100 20 cm /X2 Do Q\n";
    private const string PageNames = "/XObject << /X1 8 0 R /X2 9 0 R /X3 10 0 R >> /Font << /F1 7 0 R /T3 11 0 R >> /Pattern << /P1 8 0 R >> /ExtGState << /G1 << /SMask << /S /Luminosity /G 8 0 R >> >> >>";

    private static byte[] Image(string pixels) => Raw("/Type /XObject /Subtype /Image /Width 9 /Height 2 /ColorSpace /DeviceGray /BitsPerComponent 8", pixels + "publicrow");

    private static byte[] Document(string content, byte[] drawn, string page1 = "", params object[] extra) =>
        TwoPages(content, "/X3 Do", "<< " + PageNames + " >>", [drawn, Image(Needed), Image(Secret), .. extra], page1: page1);

    // What is drawn names /X2, which its own resources lack.
    private static readonly Dictionary<string, Func<byte[]>> Lacking = new()
    {
        ["form with empty resources"] = () => Document("/X1 Do", Raw(FormHead + "/Resources << >>", DrawsNeeded)),
        ["form with other resources"] = () => Document("/X1 Do", Raw(FormHead + OwnFont, DrawsNeeded)),
        ["form with other images"] = () => Document("/X1 Do", Raw(FormHead + "/Resources << /XObject << /Y 7 0 R >> >>", DrawsNeeded)),
        ["form whose name leads nowhere"] = () => Document("/X1 Do", Raw(FormHead + "/Resources << /XObject << /X2 99 0 R >> >>", DrawsNeeded)),
        ["form in a form"] = () => Document("/X1 Do", Raw(FormHead + "/Resources << /XObject << /In 11 0 R >> >>", "/In Do"), "", Raw(FormHead + "/Resources << >>", DrawsNeeded)),
        ["form in a form without resources"] = () => Document("/X1 Do", Raw(FormHead + "/Resources << /XObject << /In 11 0 R >> >>", "/In Do"), "",
            Raw(FormHead, "/In2 Do"), "null").Replacing("/X3 10 0 R >>", "/X3 10 0 R /In2 12 0 R >>").Replacing("12 0 obj\nnull", "12 0 obj\n<< /Length 6 /Subtype /Form /BBox [0 0 200 200] /Resources << >> >>\nstream\n/X2 Do\nendstream"),
        ["form without resources, whose name other resources hold too"] = () => Document("/X1 Do", Raw(FormHead + "/Resources << /XObject << /In 11 0 R /X2 12 0 R >> >>", "/In Do"), "",
            Raw(FormHead, DrawsNeeded), Image("nearer---")),
        ["glyph of a font without resources"] = () => Document("BT /T3 40 Tf 20 20 Td (a) Tj ET", Raw("", "1000 0 d0 q 900 0 0 900 0 0 cm /X2 Do Q"), "", Type3("8 0 R").Replace("/Resources", "/Unknown", StringComparison.Ordinal)),
        ["form a glyph without resources draws"] = () => Document("BT /T3 40 Tf 20 20 Td (a) Tj ET", Raw("", "1000 0 d0 /X1 Do"), "", Type3("8 0 R", "/XObject << /X1 12 0 R >>"), Raw(FormHead + "/Resources << >>", DrawsNeeded)),
        ["pattern"] = () => Document("/Pattern cs /P1 scn 0 0 90 90 re f", Raw(TilingHead + "/Resources << >>", DrawsNeeded)),
        ["soft mask"] = () => Document("/G1 gs 0 0 90 90 re f", Raw(FormHead + "/Resources << >> " + MaskGroup, DrawsNeeded)),
        ["appearance of a note"] = () => Document("0 g", Raw(FormHead + "/Resources << >>", DrawsNeeded), "/Annots [11 0 R]", Annotation("Stamp", "10 60 90 80", "/AP << /N 8 0 R >>")),
        ["glyph"] = () => Document("BT /T3 40 Tf 20 20 Td (a) Tj ET", Raw("", "1000 0 d0 q 900 0 0 900 0 0 cm /X2 Do Q"), "", Type3("8 0 R")),
        ["appearance of a field, from the resources of the field"] = () => TwoPages("0 g", "/X3 Do", "<< /XObject << /X3 10 0 R >> >>",
            [Raw(FormHead + "/Resources << >>", DrawsNeeded), Image(Needed), Image(Secret), Annotation("Widget", "10 60 90 80", "/FT /Tx /T (a) /AP << /N 8 0 R >> /DR << /XObject << /X2 9 0 R /X3 10 0 R >> >>")], page1: "/Annots [11 0 R]"),
    };

    public static TheoryData<string> LackingNames => [.. Lacking.Keys];

    [Theory]
    [MemberData(nameof(LackingNames))]
    public void What_the_resources_of_a_drawing_lack_stays_in_those_of_what_draws_it(string name)
    {
        var result = Extract(Lacking[name]());

        Assert.NotEmpty(PdfLeakScan.Find(result, Needed));
        Assert.Equal([], PdfLeakScan.Find(result, Secret));
    }

    [Fact]
    public void The_font_and_the_glyphs_a_form_lacks_stay()
    {
        var result = Extract(Document("/X1 Do", Raw(FormHead + "/Resources << >>", "BT /F1 9 Tf (x) Tj /T3 9 Tf (a) Tj ET"), "", Type3("12 0 R").Replace("/CharProcs <<", "/CharProcs << /b 13 0 R", StringComparison.Ordinal),
            Raw("", "1000 0 d0 0 0 900 900 re f"), Raw("", "1000 0 d0 1 1 800 800 re f")));

        Assert.NotEmpty(PdfLeakScan.Find(result, "/Helvetica"));
        Assert.NotEmpty(PdfLeakScan.Find(result, "0 0 900 900 re f"));
        Assert.Equal([], PdfLeakScan.Find(result, "1 1 800 800 re f"));
        Assert.Equal([], PdfLeakScan.Find(result, Needed));
    }

    [Fact]
    public void A_colour_space_another_one_rests_on_stays()
    {
        const string spaces = "/ColorSpace << /C1 [/Indexed [/Separation /Ink /C2 8 0 R] 1 <00FF>] /C2 [/CalRGB << /WhitePoint [0.9505 1 1.089] >>] /C3 [/CalRGB << /WhitePoint [0.9999 1 1.089] >>] >>";
        var result = Extract(TwoPages("/C1 cs 1 sc 0 0 9 9 re f", "/C3 cs", "<< " + spaces + " >>", ["<< /FunctionType 2 /Domain [0 1] /C0 [1 1 1] /C1 [1 0 0] /N 1 >>"]));

        Assert.NotEmpty(PdfLeakScan.Find(result, "0.9505"));
        Assert.Equal([], PdfLeakScan.Find(result, "0.9999"));
    }

    private const string Pixels = "q 60 0 0 60 10 10 cm BI /W 4 /H 2 /BPC 8 ";

    // The size of the data tells where it ends: what follows is read, and nothing more is kept.
    [Theory]
    [InlineData(Pixels + "/CS /G ID a EI (bc EI Q ")]
    [InlineData(Pixels + "/CS /G ID a EI <bc EI Q ")]
    [InlineData(Pixels + "/CS /G /F [] ID a EI [bcEI Q ")]
    [InlineData(Pixels + "/CS /G ID\r\na EI %bc EI Q ")]
    [InlineData("q BI /Width 4 /Height 2 /BitsPerComponent 8 /ColorSpace [/Indexed /DeviceRGB 0 <000000>] ID a EI (bc EI Q ")]
    [InlineData("q BI /W 57 /H 1 /IM true ID a EI (bc EI Q ")]
    [InlineData("q BI /W 2 /H 1 /BPC 8 /CS /CMYK ID a EI (bc EI Q ")]
    [InlineData("q BI /W 1 /H 1 /BPC 16 /CS /RGB ID  EI <\nEI Q ")]
    public void What_follows_an_inline_image_that_holds_its_own_end_stays(string image)
    {
        var result = Extract(Document(image + DrawsNeeded, Raw(FormHead, "")));

        Assert.NotEmpty(PdfLeakScan.Find(result, Needed));
        Assert.Equal([], PdfLeakScan.Find(result, Secret));
    }

    // Each may have taken the rest of the content with it: all the page names stays.
    [Theory]
    [InlineData(Pixels + "/CS /G /F /Fl ID a EI (bc EI Q ")]
    [InlineData(Pixels + "/CS /G /F /Fl ID a EI <bc EI Q ", "BT <41> Tj ET")]
    [InlineData(Pixels + "/CS /G /F /Fl ID a EI <<bc EI Q ", "/Span << /MCID 0 >> BDC EMC")]
    [InlineData(Pixels + "/CS /G /F /Fl ID a EI [bc EI Q ", "BT [(a)] TJ ET")]
    [InlineData(Pixels + "/CS /G /F /Fl ID a EI %bc EI Q ")]
    [InlineData(Pixels + "/CS /G /F /Fl ID a EI %bcEI Q ")]
    [InlineData(Pixels + "/CS /G /F /Fl ID a EI % BI bcEI Q ")]
    [InlineData(Pixels + "/CS /G /F /Fl ID a EI (bcEI Q ", Pixels + "/CS /G /F /Fl ID a) EI Q")]
    [InlineData(Pixels + "/CS /G /F /Fl ID a EI BI bcEI Q ", Pixels + "/CS /G /F /Fl ID a EI Q")]
    [InlineData(Pixels + "/CS /G /F /Fl ID a EI BI /bcEI Q ", Pixels + "/CS /G /F /Fl ID a EI Q")]
    [InlineData(Pixels + "/CS /G /F /Fl ID abcEI Q ", Pixels + "/CS /G /F /Fl ID abc EI Q")]
    [InlineData(Pixels + "/CS /G ID abc EI (Q ")]
    [InlineData(Pixels + "/CS /G /F /Fl ID abc ")]
    [InlineData("BI /W 1 ")]
    [InlineData("[ (a) 0 0 m ")]
    [InlineData("[ (a) 0 0 m ", "BT [(a)] TJ ET")]
    [InlineData("/Span << /A ")]
    [InlineData("/Span << /A 1 ", "/Span << /MCID 0 >> BDC EMC")]
    [InlineData("BT (a(b) Tj ET ")]
    [InlineData("BT <41 Tj ET ")]
    [InlineData("BT <41 Tj ET ", "BT <41> Tj ET")]
    public void All_the_resources_of_a_content_read_with_doubt_stay(string doubtful, string after = "") =>
        Assert.NotEmpty(PdfLeakScan.Find(Extract(Document(doubtful + DrawsNeeded + after, Raw(FormHead, ""))), Needed));

    [Fact]
    public void A_form_read_with_doubt_keeps_the_resources_of_the_page_too() =>
        Assert.NotEmpty(PdfLeakScan.Find(Extract(Document("/X1 Do", Raw(FormHead + "/Resources << >>", "BT (a Tj ET " + DrawsNeeded))), Needed));

    public static TheoryData<string> Usual =>
    [
        "/Span << /MCID 0 /ActualText <FEFF0041> /E null /A true >> BDC BT [(a\\)) -20 <41 4>] TJ (a(b)) Tj ET EMC",
        "q BI /W 1 /H 1 /BPC 8 /CS /G /F /AHx ID 41> EI Q q BI /W 1 /H 1 /BPC 8 /CS /C1 ID a EI Q",
        "BI /W 9 /H 1 /IM true ID ab\nEI",
        "q BI /W 1 /H 1 /BPC 8 /CS /G /F /AHx ID 41> EI Q BT /FEI 9 Tf (5 LEI) Tj [(LEI) -20 (LEI )] TJ (LEI) ' ET /GEI gs /ImEI Do /SpanEI << /ActualText (LEI) /E true >> BDC EMC % five",
        "BI /W 1 /H 1 /BPC 8 /I null /F [/AHx] ID 41> EI /CsEI cs 1 sc 0 0 9 9 re f",
        "] >> ) 1 0 0 rg",
    ];

    [Theory]
    [MemberData(nameof(Usual))]
    public void A_usual_content_is_read_without_doubt(string content) => Assert.False(ContentUse.Of(RawPdf.Ascii(content)).ReadsAll);

    // What the data holds may have changed the font, or read as a name or a text that nothing takes.
    [Theory]
    [InlineData("bcEI Q")]
    [InlineData("Q bcEI Q")]
    [InlineData("/bcEI Q")]
    [InlineData("(b) /bcEI\n1 0 0 rg")]
    [InlineData("(bcEI ) Q")]
    [InlineData("]EI Q")]
    [InlineData("/bcEI")]
    public void An_end_glued_to_the_data_of_an_inline_image_is_doubtful(string rest) =>
        Assert.True(ContentUse.Of(RawPdf.Ascii("q BI /W 4 /H 2 /BPC 8 /CS /G /F /Fl ID a EI " + rest)).ReadsAll);

    [Fact]
    public void The_data_of_an_inline_image_is_whole()
    {
        var operations = ContentStreamReader.Read(RawPdf.Ascii("BI /W 4 /H 2 /BPC 8 /CS /G ID a EI (bc EI Q BI /W 2 /H 1 /BPC 8 /CS /G ID\r\nabEI Q BI /W 9 /H 9 /BPC 8 /CS /G ID xyz EI Q")).ToList();

        Assert.Equal(["BI", "Q", "BI", "Q", "BI", "Q"], operations.Select(o => o.Operator));
        Assert.Equal(["a EI (bc", "ab", "xyz"], operations.Where(o => o.InlineData is not null).Select(o => System.Text.Encoding.Latin1.GetString(o.InlineData!)));
    }

    private static readonly string Deep = new string('[', 250) + new string(']', 250);

    [Fact]
    public void A_content_nested_too_deeply_keeps_its_resources()
    {
        // The scan reads the contents, which cannot be: the bytes of the file are looked at instead.
        byte[][] sources = [Document(Deep + " n " + DrawsNeeded, Raw(FormHead, "")), Document("/X1 Do", Raw(FormHead, Deep + " n " + DrawsNeeded)), Document("BT /T3 9 Tf (a) Tj ET", Raw("", "1000 0 d0 " + Deep + " n " + DrawsNeeded), "", Type3("8 0 R"))];

        Assert.All(sources, source => Assert.Contains(Needed, System.Text.Encoding.Latin1.GetString(Extract(source)), StringComparison.Ordinal));
    }

    [Fact]
    public void A_field_whose_appearance_is_nested_too_deeply_keeps_the_fonts_of_the_form()
    {
        var source = TwoPages("0 g", "0 g", "<< >>", [Annotation("Widget", "10 60 90 80", $"/FT /Tx /T (a) /DA ({Deep} /F1 9 Tf)")], page1: "/Annots [8 0 R]",
            catalog: "/AcroForm << /Fields [8 0 R] /DR << /Font << /F1 7 0 R >> >> >>");

        var store = PdfDocument.Open(Extract(source)).Store;

        var form = store.Get<PdfDictionary>(store.Catalog, "AcroForm");
        Assert.NotNull(store.Get<PdfDictionary>(store.Get<PdfDictionary>(store.Get<PdfDictionary>(form, "DR"), "Font"), "F1"));
    }

    [Fact]
    public void The_resources_of_a_field_keep_the_font_it_writes_with()
    {
        var source = TwoPages("0 g", "/X3 Do", "<< >>", ["<< /Font << /F1 7 0 R /F2 9 0 R >> /XObject << /X3 10 0 R >> >>", "<< /Type /Font /Subtype /Type1 /BaseFont /Courier >>", Image(Secret),
            Annotation("Widget", "10 60 90 80", "/FT /Tx /T (a) /DA (/F1 9 Tf) /DR 8 0 R")], page1: "/Annots [11 0 R]", catalog: "/AcroForm << /Fields [11 0 R] >>");

        var result = Extract(source);

        var store = PdfDocument.Open(result).Store;
        var field = (PdfDictionary)store.Resolve(store.Get<PdfArray>(PdfDocument.Open(result).GetPage(1).Dictionary, "Annots")![0])!;
        Assert.Equal(["F1"], store.Get<PdfDictionary>(store.Get<PdfDictionary>(field, "DR"), "Font")!.Entries.Select(e => e.Key));
        Assert.Equal([], PdfLeakScan.Find(result, Secret));
    }

    // From the bottom of the chain or from its top, each element is read a bounded number of times.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_chain_of_parents_outside_the_structure_tree_is_read_once(bool fromTop)
    {
        const int count = 2000;
        object[] chain = [.. Enumerable.Range(0, count).Select(i => $"<< /S /P /P {9 + i} 0 R >>"), "<< /S /P >>"];
        var document = PdfDocument.Open(TwoPages("0 g", "0 g", "<< >>", chain, catalog: "/StructTreeRoot << /Type /StructTreeRoot >>"));
        var survey = new PageSurvey(document);
        var numbers = Enumerable.Range(8, count + 1);

        Assert.All(fromTop ? numbers.Reverse() : numbers, n => Assert.False(survey.IsOfDocument(document.Store.Resolve(new PdfReference(n, 0))!)));

        Assert.InRange(survey.StructureSteps, count, 3 * count);
    }

    private const int Parts = 40;

    // Pages 1 to 40, each with resources of its own, a text and an image; they share a form, a font of drawings and a content.
    private static byte[] Sharing(string form, string formEntries)
    {
        var kids = string.Concat(Enumerable.Range(7, Parts).Select(i => $"{i} 0 R "));
        return RawPdf.Objects(
        [
            "<< /Type /Catalog /Pages 2 0 R >>",
            $"<< /Type /Pages /Kids [{kids}] /Count {Parts} >>",
            Raw(FormHead + formEntries, form),
            Type3("5 0 R").Replace("/Resources", "/Unknown", StringComparison.Ordinal),
            Raw("", "1000 0 d0 /Own Do"),
            Raw("", "/Form Do BT /T3 9 Tf (a) Tj ET"),
            .. Enumerable.Range(0, Parts).Select(i => $"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 200 200] /Contents [6 0 R {7 + Parts + i} 0 R] /Resources << /Font << /T3 4 0 R >> /XObject << /Form 3 0 R /Own {7 + (2 * Parts) + i} 0 R /Unused {7 + (2 * Parts) + ((i + 1) % Parts)} 0 R >> >> >>"),
            .. Enumerable.Range(0, Parts).Select(i => Raw("", $"{i} 0 0 1 re f")),
            .. Enumerable.Range(0, Parts).Select(i => Image($"pixels-{i:00}")),
        ]);
    }

    [Fact]
    public void A_form_the_parts_of_a_document_share_is_read_once()
    {
        var document = PdfDocument.Open(Sharing("0 0 9 9 re f", "/Resources << >>"));

        Assert.Equal(Parts, PdfEditor.Split(document).Count);

        // The form, the glyph and the content the pages join to theirs once each, and for each page its own.
        Assert.Equal(3 + Parts, document.Store.StreamReads);
    }

    // Many producers write /Contents as an array even of one stream.
    [Theory]
    [InlineData("[3 0 R]", 1)]
    [InlineData("[3 0 R 4 0 R]", 2)]
    public void Pages_that_list_the_same_contents_each_in_an_array_read_them_once(string contents, int streams)
    {
        var kids = string.Concat(Enumerable.Range(5, Parts).Select(i => $"{i} 0 R "));
        var document = PdfDocument.Open(RawPdf.Objects(
        [
            "<< /Type /Catalog /Pages 2 0 R >>",
            $"<< /Type /Pages /Kids [{kids}] /Count {Parts} >>",
            Raw("", "/X1 Do"),
            Raw("", "/X2 Do"),
            .. Enumerable.Repeat($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 200 200] /Contents {contents} /Resources << >> >>", Parts),
        ]));

        Assert.Equal(Parts, PdfEditor.Split(document).Count);
        Assert.Equal(streams, document.Store.StreamReads);
    }

    // The colour spaces of the images are looked up from each page that shares the content: once each, however many images.
    [Fact]
    public void A_content_names_the_colour_space_of_its_inline_images_once()
    {
        var images = string.Concat(Enumerable.Repeat("BI /W 1 /H 1 /BPC 8 /CS /G ID a EI BI /W 1 /H 1 /BPC 8 /CS [/I/C1 0<00>] ID a EI BI /W 1 /H 1 /BPC 8 /ColorSpace [/Indexed [/Separation /Ink /C2] 0 <00>] ID a EI\n", 500));

        Assert.Equal([("ColorSpace", "C1"), ("ColorSpace", "C2"), ("ColorSpace", "G")], ContentUse.Of(RawPdf.Ascii(images)).Names.Order());
    }

    [Theory]
    [InlineData("/Own Do", "", false)]
    [InlineData("/Own Do", "/Resources << >>", false)]
    [InlineData("BT (a) Tj ET", "/Resources << /ProcSet [/PDF] >>", false)]
    [InlineData("BT (a Tj ET", "", true)]
    public void A_part_holds_what_it_would_alone(string form, string formEntries, bool isDoubtful)
    {
        var source = Sharing(form, formEntries);

        var parts = PdfEditor.Split(PdfDocument.Open(source));

        Assert.All(parts.Index(), part =>
        {
            Assert.Equal(PdfEditor.ExtractPages(PdfDocument.Open(source), [part.Index + 1]), part.Item);
            Assert.NotEmpty(PdfLeakScan.Find(part.Item, $"pixels-{part.Index:00}"));
            Assert.Equal(isDoubtful, PdfLeakScan.Find(part.Item, $"pixels-{(part.Index + 1) % Parts:00}").Count > 0);
            Assert.Equal([], PdfLeakScan.Find(part.Item, $"pixels-{(part.Index + 2) % Parts:00}"));
        });
    }

    private static byte[] Extract(byte[] source) => PdfEditor.ExtractPages(PdfDocument.Open(source), [1]);
}
