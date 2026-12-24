// SPDX-License-Identifier: EUPL-1.2
using LyraEuropa.Documents.Pdf;
using LyraEuropa.Documents.Pdf.Editing;
using LyraEuropa.Documents.Pdf.Objects;

namespace LyraEuropa.Documents.Tests.Pdf;

/// <summary>What copying pages costs is counted, not timed: all that is gone through, as many times as the pages or the parts of a
/// document make it happen.</summary>
public sealed class PdfCopyBudgetTests
{
    private const int Pages = 50;
    private const int Names = 400;
    private const string Form = "/Type /XObject /Subtype /Form /BBox [0 0 9 9]";

    // Pages 3 to 52; the objects given start at 53, the contents of the pages, when there are any, follow them.
    private static PdfDocument Document(Func<int, string> page, Func<int, string>? content = null, params object[] objects) => PdfDocument.Open(RawPdf.Objects(
    [
        "<< /Type /Catalog /Pages 2 0 R >>",
        $"<< /Type /Pages /Kids [{string.Concat(Enumerable.Range(3, Pages).Select(i => $"{i} 0 R "))}] /Count {Pages} >>",
        .. Enumerable.Range(0, Pages).Select(i => $"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 9 9] {page(i)} >>"),
        .. objects,
        .. content is null ? [] : Enumerable.Range(0, Pages).Select(i => RawPdf.Stream("", RawPdf.Ascii(content(i)))),
    ]));

    private static string Drawn(int count) => string.Concat(Enumerable.Range(0, count).Select(i => $"/N{i} Do\n"));

    private static long Spent(PdfDocument document, int pagesPerPart = 1)
    {
        var budget = new CopyBudget();
        Assert.Equal((Pages + pagesPerPart - 1) / pagesPerPart, PdfEditor.SplitWithin(document, pagesPerPart, budget).Count);
        return budget.Spent;
    }

    // What each document has more or less of: with twice as many, each kind of work must be counted twice.
    private static readonly Dictionary<string, Func<int, PdfDocument>> Shapes = new()
    {
        ["items of an array that lead nowhere"] = n => Document(_ => "/VP 53 0 R", null, Many("[", n, "null ", "]")),
        ["fields that are none"] = n => Raw("/AcroForm << /Fields 53 0 R >>", i => i == 0 ? "/Annots [54 0 R]" : "", Many("[54 0 R ", n, "null ", "]"), Widget),
        ["notes that are none, a file for each page"] = n => Document(_ => "/Annots 53 0 R", null, Many("[", n, "null ", "]")),
        ["entries that lead to a note left out"] = n => Document(i => "/VP 53 0 R" + (i == 0 ? " /Annots [54 0 R]" : ""), null, Many("<< ", n, "/K# 54 0 R ", ">>"), Widget),
        ["short arrays that lead to a note left out"] = n => Document(i => "/VP 53 0 R" + (i == 0 ? " /Annots [54 0 R]" : ""), null, Many("[", n / 50, $"[{string.Concat(Enumerable.Repeat("54 0 R ", 50))}]", "]"), Widget),
        ["states of an appearance that are none"] = n => Document(_ => "/Annots [54 0 R]", null, Many("<< ", n, "/K# 0 ", ">>"), "<< /Type /Annot /Subtype /Widget /Rect [0 0 9 9] /AP 53 0 R >>"),
        ["bytes a filter gives to the next one"] = n => Joined("/Filter [/Fl /Fl]", Flate([.. Flate(RawPdf.Ascii("0 ")), .. new byte[n]])),
        ["bytes of a content"] = n => Joined("", RawPdf.Ascii(new string(' ', n) + "0")),
        ["parameters of a filter"] = n => Joined("/Filter [/AHx] /DecodeParms 54 0 R", RawPdf.Ascii("30>"), Many("[", n, "null ", "]")),
        ["words of a content"] = n => Joined("", RawPdf.Ascii(string.Concat(Enumerable.Repeat("n ", n)) + "0")),
        ["items of an array of a content"] = n => Joined("", RawPdf.Ascii($"[{string.Concat(Enumerable.Repeat("() ", n))}] 0")),
        ["names of a content joined to others"] = n => Document(i => $"/Contents [53 0 R {54 + i} 0 R] /Resources << >>", i => $"{i} g", RawPdf.Stream("", RawPdf.Ascii(Drawn(n)))),
        ["bytes of a string"] = n => Document(_ => "/VP 53 0 R", null, $"[({new string('a', n)})]"),
        ["letters of a name"] = n => Document(_ => "/VP 53 0 R", null, $"[/{new string('a', n)}]"),
        ["letters of a key"] = n => Document(_ => "/VP 53 0 R", null, $"<< /{new string('a', n)} 0 >>"),
        ["bytes of a stream"] = n => Document(_ => "/VP 53 0 R", null, RawPdf.Stream("", new byte[n])),
        ["fonts the form names"] = n => Raw("/AcroForm << /Fields [53 0 R] /DA 54 0 R /DR << /Font 55 0 R >> >>", _ => "/Annots [53 0 R]", Widget, Many("(", n, "/K# 9 Tf ", ")"), Many("<< ", n, "/K# 0 ", ">>")),
        ["fonts of a form that cannot be read"] = n => Raw("/AcroForm << /Fields [53 0 R] /DA (<) /DR << /Font 54 0 R >> >>", _ => "/Annots [53 0 R]", Widget, Many("<< ", n, "/K# 0 ", ">>")),
        ["drawings fonts share"] = n => Fonts("/CharProcs 54 0 R /Encoding << /Differences [97 /K0] >>", Many("<< ", n, "/K# 53 0 R ", ">>")),
        ["names of codes fonts share"] = n => Fonts("/CharProcs << /K0 53 0 R >> /Encoding << /Differences 54 0 R >>", Many("[97 ", n, "/K0 ", "]")),
        ["states a content joined to others saves"] = n => Document(i => $"/Contents [53 0 R {54 + i} 0 R] /Resources << >>", i => $"{i} g", RawPdf.Stream("", RawPdf.Ascii(Many("", n, "q ", "")))),
        ["states a content joined to others restores"] = n => Document(i => $"/Contents [53 0 R {54 + i} 0 R] /Resources << >>", i => $"{i} g", RawPdf.Stream("", RawPdf.Ascii(Many("", n, "/F 9 Tf Q ", "")))),
        ["fields above a note"] = n => Raw("", _ => "/Annots [<< /Type /Annot /Subtype /Widget /Rect [0 0 9 9] /Parent 53 0 R >>]", [.. Enumerable.Range(0, n).Select(i => $"<< /T (f) /Parent {54 + i} 0 R >>"), "<< /T (f) >>"]),
        ["text a field is written with"] = n => Raw("/AcroForm << /Fields [53 0 R] >>", _ => "/Annots [53 0 R]", $"<< /Type /Annot /Subtype /Widget /Rect [0 0 9 9] /T (a) /DA ({new string(' ', n)}) >>"),
        ["states of an appearance"] = n => Document(_ => "/Annots [55 0 R] /Resources << >>", null, Many("<< ", n, "/K# 54 0 R ", ">>"), RawPdf.Stream(Form, RawPdf.Ascii("f")), "<< /Type /Annot /Subtype /Widget /Rect [0 0 9 9] /AP << /N 53 0 R >> >>"),
        ["names of a form pages draw"] = n => Drawing(Many("", n, "/K# Do ", "")),
        ["inline images of a form pages draw"] = n => Drawing(Many("", n, "BI /W 1 /H 1 /BPC 8 /CS /G ID a EI ", "")),
        ["glyphs of a font pages show one of"] = n => Document(i => $"/Contents {55 + i} 0 R /Resources << /Font << /T3 53 0 R >> >>", _ => "/T3 9 Tf <00> Tj",
            $"<< /Type /Font /Subtype /Type3 /FontBBox [0 0 9 9] /FontMatrix [1 0 0 1 0 0] /CharProcs {Many("<< ", n, "/K# 54 0 R ", ">>")} /Encoding << /Differences [0 /K7] >> >>", RawPdf.Stream("", RawPdf.Ascii("9 0 d0 0 0 9 9 re f"))),
        ["letters of a resource"] = n => Document(_ => $"/Contents 53 0 R /Resources << /XObject << /{new string('a', n)} 54 0 R >> >>", null, RawPdf.Stream("", RawPdf.Ascii($"/{new string('a', n)} Do")), RawPdf.Stream("", [])),
        ["letters of a drawing of a font"] = n => Document(_ => "/Contents 55 0 R /Resources << /Font << /T3 53 0 R >> >>", null,
            $"<< /Type /Font /Subtype /Type3 /FontBBox [0 0 9 9] /FontMatrix [1 0 0 1 0 0] /CharProcs << /{new string('a', n)} 54 0 R >> /Encoding << /Differences 56 0 R >> >>", RawPdf.Stream("", RawPdf.Ascii("9 0 d0")),
            RawPdf.Stream("", RawPdf.Ascii("/T3 9 Tf <00> Tj")), $"[0 /{new string('a', n)}]"),
        ["letters of the title"] = n => PdfDocument.Open(RawPdf.Ascii(System.Text.Encoding.Latin1.GetString(RawPdf.Objects(
        [
            "<< /Type /Catalog /Pages 2 0 R >>",
            $"<< /Type /Pages /Kids [{string.Concat(Enumerable.Range(3, Pages).Select(i => $"{i} 0 R "))}] /Count {Pages} >>",
            .. Enumerable.Repeat("<< /Type /Page /Parent 2 0 R /MediaBox [0 0 9 9] >>", Pages),
            $"<< /Title ({new string('a', n)}) >>",
        ])).Replace("/Root 1 0 R", "/Root 1 0 R /Info 53 0 R", StringComparison.Ordinal))),
        ["operands too many"] = n => Drawing(Many("", n, "0 ", "n")),
        ["notes a list repeats"] = n => Document(_ => "/VP 53 0 R /Annots [54 0 R]", null, Many("[", n, "54 0 R ", "]"), Widget),
        ["fonts a form may be written with"] = n => Document(_ => "/Contents 54 0 R /Resources << /XObject << /X 55 0 R >> /Font 53 0 R >>", null, Many("<< ", n / 10, "/K# << /Subtype /Type3 /CharProcs << >> >> ", ">>"),
            RawPdf.Stream("", RawPdf.Ascii(Many("", n / 10, "/K# 9 Tf <00> Tj ", "/X Do"))), RawPdf.Stream(Form, RawPdf.Ascii("<01> Tj"))),
        ["bytes of a program that is a text"] = n => Fonts("/CharProcs << /K0 53 0 R >> /Encoding << /Differences [97 /K0] >> /FontDescriptor << /FontFile 54 0 R >>", RawPdf.Stream("", new byte[n])),
        ["objects of a new file"] = n => Document(_ => "/VP 53 0 R", null, [$"[{string.Concat(Enumerable.Range(54, n).Select(i => $"{i} 0 R "))}]", .. Enumerable.Repeat("0", n)]),
        ["bytes of a program fonts share"] = n => Fonts("/CharProcs << /K0 53 0 R >> /Encoding << /Differences [97 /K0] >> /FontDescriptor 54 0 R", "<< /Type /FontDescriptor /FontFile 55 0 R >>", RawPdf.Stream("/Filter [/Fl /Fl]", Flate([.. Flate(RawPdf.Ascii("0 ")), .. new byte[n]]))),
    };

    private const string Widget = "<< /Type /Annot /Subtype /Widget /Rect [0 0 9 9] /T (a) >>";

    private static string Many(string start, int count, string item, string end) => start + string.Concat(Enumerable.Range(0, count).Select(i => item.Replace("#", i.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal))) + end;

    private static byte[] Flate(byte[] data)
    {
        using var output = new MemoryStream();
        using (var packed = new System.IO.Compression.ZLibStream(output, System.IO.Compression.CompressionLevel.Optimal, leaveOpen: true))
        {
            packed.Write(data);
        }

        return output.ToArray();
    }

    // As above, with entries of the catalog.
    private static PdfDocument Raw(string catalog, Func<int, string> page, params object[] objects) => PdfDocument.Open(RawPdf.Objects(
    [
        $"<< /Type /Catalog /Pages 2 0 R {catalog} >>",
        $"<< /Type /Pages /Kids [{string.Concat(Enumerable.Range(3, Pages).Select(i => $"{i} 0 R "))}] /Count {Pages} >>",
        .. Enumerable.Range(0, Pages).Select(i => $"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 9 9] {page(i)} >>"),
        .. objects,
    ]));

    // A content that ends in the middle of an operator, which the rest of each page ends: it is read again with each.
    private static PdfDocument Joined(string entries, byte[] data, params object[] objects) =>
        Document(i => $"/Contents [53 0 R {54 + objects.Length + i} 0 R] /Resources << >>", _ => "g", [RawPdf.Stream(entries, data), .. objects]);

    private static PdfDocument Drawing(string form) =>
        Document(_ => "/Resources << /XObject << /F 53 0 R >> >> /Contents 54 0 R", null, RawPdf.Stream(Form, RawPdf.Ascii(form)), RawPdf.Stream("", RawPdf.Ascii("/F Do")));

    // Fifty fonts, each shown once on every page.
    private static PdfDocument Fonts(string entries, params object[] objects) => Raw("", _ => $"/Contents {53 + 1 + objects.Length} 0 R /Resources << /Font {53 + 2 + objects.Length} 0 R >>",
    [
        RawPdf.Stream("", RawPdf.Ascii("9 0 d0")),
        .. objects,
        RawPdf.Stream("", RawPdf.Ascii(Many("", Pages, "/F# 9 Tf (a) Tj ", ""))),
        Many("<< ", Pages, $"/F# << /Type /Font /Subtype /Type3 /FontBBox [0 0 9 9] /FontMatrix [1 0 0 1 0 0] {entries} >> ", ">>"),
    ]);

    // The steps for each unit more, in the fifty files of the fifty pages, or for the fifty fonts.
    [Theory]
    [InlineData("items of an array that lead nowhere", 51)]
    [InlineData("fields that are none", 52.125)]
    [InlineData("notes that are none, a file for each page", 164.625)]
    [InlineData("entries that lead to a note left out", 56.835)]
    [InlineData("short arrays that lead to a note left out", 57.27)]
    [InlineData("states of an appearance that are none", 110.498)]
    [InlineData("bytes a filter gives to the next one", 6.3817)]
    [InlineData("bytes of a content", 7.1562)]
    [InlineData("parameters of a filter", 102)]
    [InlineData("words of a content", 20.6875)]
    [InlineData("items of an array of a content", 78.8438)]
    [InlineData("names of a content joined to others", 116.959)]
    [InlineData("bytes of a string", 0.7812)]
    [InlineData("letters of a name", 0.7812)]
    [InlineData("letters of a key", 0.7812)]
    [InlineData("bytes of a stream", 0.7812)]
    [InlineData("fonts the form names", 268.701)]
    [InlineData("fonts of a form that cannot be read", 56.25)]
    [InlineData("drawings fonts share", 800)]
    [InlineData("names of codes fonts share", 102.562)]
    [InlineData("states a content joined to others saves", 52.9375)]
    [InlineData("states a content joined to others restores", 60.6875)]
    [InlineData("fields above a note", 626.25)]
    [InlineData("text a field is written with", 7.0312)]
    [InlineData("states of an appearance", 241.748)]
    [InlineData("names of a form pages draw", 124.209)]
    [InlineData("inline images of a form pages draw", 33.3438)]
    [InlineData("glyphs of a font pages show one of", 16)]
    [InlineData("letters of a resource", 1.6875)]
    [InlineData("letters of a drawing of a font", 1.5625)]
    [InlineData("letters of the title", 6.25)]
    [InlineData("objects of a new file", 463.625)]
    [InlineData("operands too many", 2.6875)]
    [InlineData("notes a list repeats", 57.375)]
    [InlineData("fonts a form may be written with", 76.6614)]
    [InlineData("bytes of a program that is a text", 19.5312)]
    [InlineData("bytes of a program fonts share", 6.2566)]
    public void All_that_is_gone_through_costs(string shape, double expected)
    {
        const int size = 6400;

        var steps = (Spent(Shapes[shape](2 * size)) - Spent(Shapes[shape](size))) / (double)size;

        Assert.InRange(steps, 0.996 * expected, 1.004 * expected);
    }

    [Fact]
    public void A_part_does_not_go_through_the_fields_of_the_others()
    {
        const int fields = 2000;
        var numbers = string.Concat(Enumerable.Range(53, fields).Select(i => $"{i} 0 R "));
        var document = PdfDocument.Open(RawPdf.Objects(
        [
            $"<< /Type /Catalog /Pages 2 0 R /AcroForm << /Fields [{numbers} 7 null] >> >>",
            $"<< /Type /Pages /Kids [{string.Concat(Enumerable.Range(3, Pages).Select(i => $"{i} 0 R "))}] /Count {Pages} >>",
            .. Enumerable.Range(0, Pages).Select(i => $"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 9 9] /Annots [{53 + i + 1} 0 R {53 + i} 0 R] >>"),
            .. Enumerable.Range(0, fields).Select(i => $"<< /Type /Annot /Subtype /Widget /Rect [0 0 9 9] /T (f{i}) >>"),
        ]));
        var array = document.Store.Get<PdfArray>(document.Store.Get<PdfDictionary>(document.Store.Catalog, "AcroForm"), "Fields")!;

        var items = new PageSelection(new PageSurvey(document), [document.GetPage(10)]).ItemsOf(array);

        Assert.Equal(["62 0 R", "63 0 R", "7", "null"], items.Select(i => i is PdfNull ? "null" : i.ToString()));
    }

    // The file says where the object is, but it is not there: looking for it reads the whole file.
    [Fact]
    public void An_object_the_file_lacks_is_searched_once()
    {
        var source = RawPdf.Objects("<< /Type /Catalog /Pages 2 0 R >>", "<< /Type /Pages /Kids [3 0 R] /Count 1 >>", "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 9 9] >>", "(gone)");
        var text = System.Text.Encoding.Latin1.GetString(source);
        var store = PdfDocument.Open(RawPdf.Ascii(text.Replace("4 0 obj", "9 0 obj", StringComparison.Ordinal))).Store;

        Assert.All(Enumerable.Repeat(new PdfReference(4, 0), 100), reference => Assert.Null(store.Resolve(reference)));

        Assert.Equal(1, store.Searches);
    }

    [Fact]
    public void The_budget_grows_with_the_document_and_with_the_pages_the_caller_asks_for_again()
    {
        CopyBudget.For(30, 10).Count(3L * CopyBudget.MaxPerCall);
        CopyBudget.For(10, 10, 1000).Count(CopyBudget.MaxPerCall + (1000 * CopyBudget.StepsPerByte));
        Assert.Throws<InvalidDataException>(() => CopyBudget.For(30, 10).Count((3L * CopyBudget.MaxPerCall) + 1));
        Assert.Throws<InvalidDataException>(() => CopyBudget.For(5, 10).Count(CopyBudget.MaxPerCall + 1L));
        Assert.Throws<InvalidDataException>(() => CopyBudget.For(10, 10, 1000).Count(CopyBudget.MaxPerCall + (1000 * CopyBudget.StepsPerByte) + 1));
    }

    // What is copied for a file and the files already written count together; once written, a file counts by its size alone.
    [Fact]
    public void The_new_files_of_a_call_are_limited_together()
    {
        var budget = new CopyBudget();
        budget.Write(CopyBudget.MaxOutput / 2);
        budget.Finish(CopyBudget.MaxOutput / 2);
        budget.Write(CopyBudget.MaxOutput / 2);

        var refused = Assert.Throws<InvalidDataException>(() => budget.Write(1));

        Assert.StartsWith("The new files would take more than 512 MiB together", refused.Message, StringComparison.Ordinal);
        Assert.EndsWith("Copy fewer pages at a time, or put more pages in each file.", refused.Message, StringComparison.Ordinal);
        Assert.False(budget.IsExceeded);
        new CopyBudget().Finish(CopyBudget.MaxOutput);
        Assert.Throws<InvalidDataException>(() => new CopyBudget().Finish(CopyBudget.MaxOutput + 1));
    }

    [Fact]
    public void The_new_files_may_be_larger_for_a_larger_document_and_for_pages_asked_for_again()
    {
        const long more = CopyBudget.OutputPerByte * 1000;

        CopyBudget.For(10, 10, 1000).Finish(CopyBudget.MaxOutput + more);
        CopyBudget.For(30, 10, 1000).Finish(CopyBudget.MaxOutput + (3 * more));
        Assert.Throws<InvalidDataException>(() => CopyBudget.For(10, 10, 1000).Finish(CopyBudget.MaxOutput + more + 1));
        Assert.Throws<InvalidDataException>(() => CopyBudget.For(30, 10, 1000).Finish(CopyBudget.MaxOutput + (3 * more) + 1));
    }

    // The image is copied into the file of each page: with room for all but the last byte, the last file is refused.
    [Theory]
    [InlineData(0, true)]
    [InlineData(1, false)]
    public void A_split_counts_the_size_of_every_file(int less, bool isCopied)
    {
        var document = Document(i => $"/Contents {54 + i} 0 R /Resources << /XObject << /I 53 0 R >> >>", _ => "/I Do", RawPdf.Stream("/Type /XObject /Subtype /Image /Width 100 /Height 100 /ColorSpace /DeviceGray /BitsPerComponent 8", new byte[10_000]));
        var all = new CopyBudget();
        var size = PdfEditor.SplitWithin(document, 1, all).Sum(file => file.LongLength);
        var budget = new CopyBudget();
        budget.Finish(CopyBudget.MaxOutput - size + less);

        var refused = Record.Exception(() => PdfEditor.SplitWithin(document, 1, budget));

        Assert.InRange(size, Pages * 10_000, long.MaxValue);
        Assert.Equal(size, all.Written);
        Assert.Equal(isCopied, refused is null);
        Assert.True(isCopied || refused is InvalidDataException);
    }

    // The size of the file allows more work, so that a large document made of pages of its own is copied.
    [Fact]
    public void A_call_is_allowed_more_for_a_larger_file()
    {
        var document = Document(_ => "/VP 53 0 R", null, Many("[", 1000, "null ", "]"));

        Assert.Equal(CopyBudget.MaxPerCall + (CopyBudget.StepsPerByte * document.Store.FileLength), CopyBudget.For(Pages, Pages, document.Store.FileLength).BytesLeft / 8);
    }

    private static CountedObjects Counted(CopyBudget budget, string entries, byte[] data, out PdfStream stream)
    {
        var store = PdfDocument.Open(RawPdf.Objects("<< /Type /Catalog /Pages 2 0 R >>", "<< /Type /Pages /Kids [] /Count 0 >>", RawPdf.Stream(entries, data))).Store;
        stream = (PdfStream)store.Resolve(new PdfReference(3, 0))!;
        return new CountedObjects(store, budget);
    }

    // Neither a filter that gives more than what is left nor what it gives already, taken for damaged data, lets the call go on.
    [Theory]
    [InlineData(0)]
    [InlineData(1000)]
    public void Decoding_more_than_what_is_left_ends_the_call(int less)
    {
        var budget = new CopyBudget();
        var objects = Counted(budget, "/Filter /FlateDecode", Flate(new byte[100_000]), out var stream);
        budget.Read(budget.BytesLeft - 100_000 + less);

        Assert.Throws<InvalidDataException>(() => objects.Read(stream, out _));
        Assert.True(budget.IsExceeded);
    }

    // A small stream may unpack to a hundred megabytes: no more of it is made than the call may still read.
    [Fact]
    public void No_more_is_decoded_than_what_is_left()
    {
        var budget = new CopyBudget();
        var objects = Counted(budget, "/Filter /FlateDecode", Flate(new byte[50_000_000]), out var stream);
        budget.Read(budget.BytesLeft - 200_000);

        var before = GC.GetAllocatedBytesForCurrentThread();
        Assert.Throws<InvalidDataException>(() => objects.Read(stream, out _));

        Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, 5_000_000);
    }

    // Each page gives the form other resources to look its names up in; what they lead to is kept until the file is written.
    [Theory]
    [InlineData(39_000, true)]
    [InlineData(42_000, false)]
    public void The_names_looked_up_in_the_resources_of_others_are_limited_for_each_file(int names, bool isCopied)
    {
        var document = Document(i => $"/Contents 53 0 R /Resources << /XObject << /X 54 0 R /U {i} >> >>", null, RawPdf.Stream("", RawPdf.Ascii("/X Do")), RawPdf.Stream(Form, RawPdf.Ascii(Many("", names, "/K# Do ", ""))));

        Assert.Equal(isCopied, Record.Exception(() => PdfEditor.SplitWithin(document, Pages, new CopyBudget())) is not InvalidDataException);
        Assert.Equal(Pages, PdfEditor.SplitWithin(document, 1, new CopyBudget()).Count);
    }

    [Fact]
    public void A_content_too_long_to_read_ends_the_call_rather_than_be_taken_for_damaged()
    {
        var budget = new CopyBudget();
        var objects = Counted(budget, "", [], out _);
        budget.Read(budget.BytesLeft - 10);

        Assert.Throws<InvalidDataException>(() => ContentUse.Of(RawPdf.Ascii(string.Concat(Enumerable.Repeat("0 g ", 100))), objects));
        Assert.True(ContentUse.Of(RawPdf.Ascii(new string('[', 300)), Counted(new CopyBudget(), "", [], out _)).ReadsAll);
    }

    [Fact]
    public void A_stream_that_cannot_be_decoded_is_tried_once()
    {
        var objects = Counted(new CopyBudget(), "/Filter /Unknown", [1, 2, 3], out var stream);

        Assert.All(Enumerable.Range(0, 3), _ => Assert.Null(objects.Read(stream, out var _)));
        Assert.Equal(1, objects.Store.StreamReads);
    }

    // The same operators, whole or cut between any two of them into streams read apart, against a plain reading of the format.
    [Fact]
    public void Contents_read_apart_use_what_they_use_joined()
    {
        string[] operators = ["q", "q", "Q", "Q", "/F1 9 Tf", "/F2 9 Tf", "(a) Tj", "[(b) 9 (c)] TJ", "(d) '", "/G1 gs", "/X1 Do", "/C1 cs", "0 0 9 9 re f"];
        var random = new Random(24);
        for (var round = 0; round < 3000; round++)
        {
            var content = Enumerable.Range(0, random.Next(1, 25)).Select(_ => operators[random.Next(operators.Length)]).ToList();
            var parts = new List<ContentPart>();
            for (var start = 0; start < content.Count;)
            {
                var count = random.Next(1, content.Count - start + 1);
                parts.Add(ContentPart.Read(RawPdf.Ascii(string.Join(' ', content.Skip(start).Take(count))), null)!);
                start += count;
            }

            var expected = Plain(content);
            Assert.All(parts, part => Assert.True(part.IsSeparate));
            Assert.Equal(expected, Told(ContentUse.Of(parts)));
            Assert.Equal(expected, Told(ContentUse.Of(RawPdf.Ascii(string.Join(' ', content)))));
        }
    }

    private static string Told(ContentUse use) => string.Join(' ', use.Names.Select(n => n.Name).Order(StringComparer.Ordinal)) + "|" + Told("", use.Borrowed)
        + string.Concat(use.Shown.Where(s => !s.Codes.IsEmpty).OrderBy(s => s.Name, StringComparer.Ordinal).Select(s => Told(s.Name, s.Codes)));

    private static string Told(string name, CodeSet codes) => $" {name}:{System.Text.Encoding.ASCII.GetString([.. codes.Codes()])}";

    private static string Plain(List<string> content)
    {
        var (font, saved, names, shown) = ("", new Stack<string>(), new SortedSet<string>(StringComparer.Ordinal), new SortedDictionary<string, SortedSet<char>>(StringComparer.Ordinal) { [""] = [] });
        foreach (var operation in content)
        {
            if (operation[0] == '/')
            {
                names.Add(operation[1..3]);
            }

            font = operation == "Q" && saved.Count > 0 ? saved.Pop() : operation.EndsWith("Tf", StringComparison.Ordinal) ? operation[1..3] : font;
            if (operation == "q")
            {
                saved.Push(font);
            }

            foreach (var code in operation.Where((c, i) => i > 0 && operation[i - 1] == '('))
            {
                shown.TryAdd(font, []);
                shown[font].Add(code);
            }
        }

        if (names.Contains("G1"))
        {
            shown["G1"] = [.. shown.Values.SelectMany(codes => codes)];
        }

        return string.Join(' ', names) + "|" + string.Concat(shown.Where(s => s.Value.Count > 0 || s.Key.Length == 0).Select(s => $" {s.Key}:{string.Concat(s.Value)}"));
    }

    [Theory]
    [InlineData("0 g", true)]
    [InlineData("0 g \n", true)]
    [InlineData("0 g 1", false)]
    [InlineData("0 g % end", false)]
    [InlineData("BI /W 1 /H 1 /BPC 8 /CS /G ID a EI", false)]
    public void A_stream_is_read_apart_only_when_what_follows_changes_nothing(string content, bool expected) =>
        Assert.Equal(expected, ContentPart.Read(RawPdf.Ascii(content), null)!.IsSeparate);

    [Fact]
    public void A_set_of_codes_holds_what_was_joined()
    {
        byte[] codes = [0, 1, 127, 128, 200, 255];
        var set = CodeSet.Of(codes);

        Assert.Equal(codes, set.Codes());
        Assert.Equal([1, 200], set.Except(CodeSet.Of([0, 127, 128, 255, 9])).Codes());
        Assert.Equal(256, (set | CodeSet.All).Codes().Count());
        Assert.True(set.Except(CodeSet.All).IsEmpty);
    }

    [Theory]
    [InlineData(5)]
    [InlineData(17)]
    [InlineData(40)]
    public void A_dictionary_of_any_size_finds_its_entries_after_each_change(int count)
    {
        var dictionary = new PdfDictionary();
        var expected = new List<KeyValuePair<string, double>>();
        for (var i = 0; i < count; i++)
        {
            dictionary.SetNumber($"K{i}", i);
            expected.Add(new($"K{i}", i));
        }

        for (var i = 0; i < count - 1; i += 3)
        {
            Assert.True(dictionary.Remove($"K{i}"));
            Assert.False(dictionary.Remove($"K{i}"));
            expected.RemoveAll(e => e.Key == $"K{i}");
            dictionary.SetNumber($"K{i + 1}", -i);
            expected[expected.FindIndex(e => e.Key == $"K{i + 1}") is >= 0 and var at ? at : throw new InvalidOperationException()] = new($"K{i + 1}", -i);
            Assert.All(expected, e => Assert.Equal(e.Value, PdfNumber.ValueOf(dictionary[e.Key])));
            Assert.Null(dictionary[$"K{i}"]);
            Assert.Equal(expected.Select(e => e.Key), dictionary.Entries.Select(e => e.Key));
        }
    }
}
