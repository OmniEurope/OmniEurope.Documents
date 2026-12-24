// SPDX-License-Identifier: EUPL-1.2
using System.Text;
using LyraEuropa.Documents.Pdf;
using LyraEuropa.Documents.Pdf.Editing;
using LyraEuropa.Documents.Tests.Pdf;

namespace LyraEuropa.Documents.StressTests;

/// <summary>Copying some pages of a document follows what they reach: chains, loops and shared resources made to make that
/// endless end within bounds.</summary>
public sealed class PageCopyScaleTests
{
    private const int Chain = 20_000;
    private const string Form = "/Type /XObject /Subtype /Form /BBox [0 0 9 9]";

    [Fact]
    public void A_long_chain_of_forms_without_resources_is_followed()
    {
        var names = string.Concat(Enumerable.Range(0, Chain).Select(i => $"/X{i} {6 + i} 0 R "));
        var forms = Enumerable.Range(1, Chain).Select(i => RawPdf.Stream(Form, RawPdf.Ascii($"/X{i} Do")));

        var result = First([$"<< /XObject << {names} >> >>", .. forms], "/X0 Do", "/Resources 5 0 R");

        Assert.Equal(1, PdfDocument.Open(result).PageCount);
        Assert.Contains($"/X{Chain - 1} Do", Encoding.Latin1.GetString(result), StringComparison.Ordinal);
    }

    [Fact]
    public void A_long_chain_of_colour_space_names_is_followed()
    {
        var names = string.Concat(Enumerable.Range(0, Chain).Select(i => $"/C{i} /C{i + 1} "));

        Assert.NotEmpty(First([$"<< /ColorSpace << {names} >> >>"], "/C0 cs", "/Resources 5 0 R"));
    }

    [Fact]
    public void Loops_end()
    {
        object[] objects =
        [
            "<< /T (a) /Parent 6 0 R /Kids [5 0 R 6 0 R 7 0 R] >>",
            "<< /T (b) /Parent 5 0 R /Kids [5 0 R] >>",
            "<< /Type /Annot /Subtype /Widget /Rect [1 1 9 9] /Parent 5 0 R /IRT 7 0 R /A << /S /GoTo /SD [8 0 R /Fit] >> >>",
            "<< /S /P /P 9 0 R >>",
            "<< /S /P /P 8 0 R >>",
            RawPdf.Stream(Form + " /Resources << /XObject << /X1 10 0 R >> >>", RawPdf.Ascii("/X1 Do")),
        ];

        Assert.NotEmpty(First(objects, "/X1 Do /C1 cs", "/Annots [7 0 R] /Resources << /XObject << /X1 10 0 R >> /ColorSpace << /C1 /C1 >> >>"));
    }

    [Fact]
    public void Thousands_of_pages_that_draw_thousands_of_shared_forms_are_refused()
    {
        const int pages = 3000;
        var content = 3 + pages;
        var names = string.Concat(Enumerable.Range(0, pages).Select(i => $"/X{i} {content + 2 + i} 0 R "));
        var kids = string.Concat(Enumerable.Range(3, pages).Select(i => $"{i} 0 R "));
        object[] objects =
        [
            "<< /Type /Catalog /Pages 2 0 R >>",
            $"<< /Type /Pages /Kids [{kids}] /Count {pages} >>",
            .. Enumerable.Repeat($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 9 9] /Contents {content} 0 R /Resources << /XObject {content + 1} 0 R >> >>", pages),
            RawPdf.Stream("", RawPdf.Ascii("/X0 Do")),
            $"<< {names} >>",
            .. Enumerable.Range(1, pages).Select(i => RawPdf.Stream(Form, RawPdf.Ascii($"/X{i} Do"))),
        ];
        var source = PdfDocument.Open(RawPdf.Objects(objects));

        Assert.Throws<InvalidDataException>(() => PdfEditor.ExtractPages(source, "1-2999"));
    }

    [Fact]
    public void A_form_of_thousands_of_pages_is_split_page_by_page()
    {
        const int pages = 3000;
        var kids = string.Concat(Enumerable.Range(4, pages).Select(i => $"{i} 0 R "));
        var widgets = string.Concat(Enumerable.Range(4 + pages, pages).Select(i => $"{i} 0 R "));
        object[] objects =
        [
            "<< /Type /Catalog /Pages 2 0 R /AcroForm << /Fields [3 0 R] >> >>",
            $"<< /Type /Pages /Kids [{kids}] /Count {pages} >>",
            $"<< /T (root) /FT /Tx /Kids [{widgets}] >>",
            .. Enumerable.Range(0, pages).Select(i => $"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 9 9] /Annots [{4 + pages + i} 0 R] >>"),
            .. Enumerable.Range(0, pages).Select(i => $"<< /Type /Annot /Subtype /Widget /Rect [1 1 9 9] /T (f{i}) /V (value-{i}-) /Parent 3 0 R >>"),
        ];

        var parts = PdfEditor.Split(PdfDocument.Open(RawPdf.Objects(objects)));

        Assert.Equal(pages, parts.Count);
        Assert.All(parts.Index(), p => Assert.Equal($"value-{p.Index}-", Encoding.Latin1.GetString(p.Item).Split("/V (")[1].Split(')')[0]));
        Assert.All(parts, p => Assert.Single(Encoding.Latin1.GetString(p).Split("/V (").Skip(1)));
    }

    [Fact]
    public void Hundreds_of_unreadable_pages_that_share_thousands_of_names_are_copied()
    {
        const int pages = 500;
        var names = string.Concat(Enumerable.Range(0, 5000).Select(i => $"/X{i} 5 0 R "));

        var result = PdfEditor.ExtractPages(PdfDocument.Open(Shared(pages, "(", "/Resources 4 0 R", $"<< /XObject << {names} >> >>", RawPdf.Stream(Form, RawPdf.Ascii("f")))), $"1-{pages - 1}");

        Assert.Equal(pages - 1, PdfDocument.Open(result).PageCount);
        Assert.Contains("/X4999 ", Encoding.Latin1.GetString(result), StringComparison.Ordinal);
    }

    [Fact]
    public void Thousands_of_pages_with_resources_of_their_own_show_the_glyphs_of_the_same_fonts()
    {
        const int pages = 3000;
        var glyphs = string.Concat(Enumerable.Range(0, 256).Select(i => $"/g{i} 5 0 R "));
        var codes = string.Concat(Enumerable.Range(0, 256).Select(i => i.ToString("X2", System.Globalization.CultureInfo.InvariantCulture)));
        var font = $"<< /Type /Font /Subtype /Type3 /FontBBox [0 0 9 9] /FontMatrix [1 0 0 1 0 0] /CharProcs << {glyphs} >> /Encoding << /Differences [0 {string.Concat(Enumerable.Range(0, 256).Select(i => $"/g{i} "))}] >> >>";

        var result = PdfEditor.ExtractPages(PdfDocument.Open(Shared(pages, $"/T3 9 Tf <{codes}> Tj", "/Resources << /Font << /T3 4 0 R >> >>", font, RawPdf.Stream("", RawPdf.Ascii("9 0 d0 0 0 9 9 re f")))), $"1-{pages - 1}");

        Assert.Equal(pages - 1, PdfDocument.Open(result).PageCount);
        Assert.Contains("/g255 ", Encoding.Latin1.GetString(result), StringComparison.Ordinal);
    }

    // The glyphs, or the forms, have no resources: each of them names an image of the page that shows it.
    [Theory]
    [InlineData(6000, 200, 1, true)]
    [InlineData(20_000, 200, 1, true)]
    [InlineData(6000, 200, 200, true)]
    [InlineData(6000, 140, 1, false)]
    [InlineData(6000, 140, 140, false)]
    public void Thousands_of_pages_with_resources_of_their_own_draw_hundreds_of_contents_without_any(int pages, int drawn, int images, bool isFont)
    {
        var first = 5 + drawn;
        var codes = string.Concat(Enumerable.Range(0, drawn).Select(i => i.ToString("X2", System.Globalization.CultureInfo.InvariantCulture)));
        var glyphs = string.Concat(Enumerable.Range(0, drawn).Select(i => $"/g{i} {5 + i} 0 R "));
        var font = $"<< /Type /Font /Subtype /Type3 /FontBBox [0 0 9 9] /FontMatrix [1 0 0 1 0 0] /CharProcs << {glyphs} >> /Encoding << /Differences [0 {string.Concat(Enumerable.Range(0, drawn).Select(i => $"/g{i} "))}] >> >>";
        var content = isFont ? $"/T3 9 Tf <{codes}> Tj" : string.Concat(Enumerable.Range(0, drawn).Select(i => $"/g{i} Do "));
        var names = string.Concat(Enumerable.Range(0, images).Select(i => $"/I{i} {first} 0 R "));

        // The names of the forms are written once, in a dictionary the resources of all the pages lead to.
        var page = isFont ? $"/Resources << /Font << /T3 4 0 R >> /XObject << {names} /Secret {first + 1} 0 R >> >>" : $"/Resources << /XObject {first + 2} 0 R /Unused 0 >>";
        var result = PdfEditor.ExtractPages(PdfDocument.Open(Shared(pages, content, page,
        [
            font,
            .. Enumerable.Range(0, drawn).Select(i => RawPdf.Stream(isFont ? "" : Form, RawPdf.Ascii($"{(isFont ? "9 0 d0 " : "")}/I{i % images} Do"))),
            RawPdf.Stream("/Type /XObject /Subtype /Image /Width 6 /Height 1 /ColorSpace /DeviceGray /BitsPerComponent 8", RawPdf.Ascii("needed")),
            RawPdf.Stream("/Type /XObject /Subtype /Image /Width 6 /Height 1 /ColorSpace /DeviceGray /BitsPerComponent 8", RawPdf.Ascii("secret")),
            $"<< {glyphs} {names} /Secret {first + 1} 0 R >>",
        ])), $"1-{pages - 1}");

        var text = Encoding.Latin1.GetString(result);
        Assert.Equal(pages - 1, PdfDocument.Open(result).PageCount);
        Assert.Contains("needed", text, StringComparison.Ordinal);
        Assert.Contains($"/I{images - 1} ", text, StringComparison.Ordinal);
        Assert.DoesNotContain("secret", text, StringComparison.Ordinal);
    }

    // Each page has a content of its own: together they name more than may be looked up again.
    [Fact]
    public void Names_read_for_the_first_time_are_not_limited()
    {
        const int pages = 300;
        const int names = 7100;
        var kids = string.Concat(Enumerable.Range(3, pages).Select(i => $"{i} 0 R "));
        var content = RawPdf.Stream("", RawPdf.Ascii(string.Concat(Enumerable.Range(0, names).Select(i => $"/{i:x} Do\n"))));
        var source = PdfDocument.Open(RawPdf.Objects(
        [
            "<< /Type /Catalog /Pages 2 0 R >>",
            $"<< /Type /Pages /Kids [{kids}] /Count {pages} >>",
            .. Enumerable.Range(0, pages).Select(i => $"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 9 9] /Contents {3 + pages + i} 0 R /Resources << >> >>"),
            .. Enumerable.Repeat(content, pages),
        ]));

        Assert.Equal(pages - 1, PdfDocument.Open(PdfEditor.ExtractPages(source, $"1-{pages - 1}")).PageCount);
        Assert.Equal(pages, PdfEditor.Split(source).Count);
    }

    [Theory]
    [InlineData("/G")]
    [InlineData("[/I/G 0<00>]")]
    [InlineData("/C1")]
    public void Thousands_of_pages_share_a_letterhead_of_a_thousand_inline_images(string space)
    {
        const int pages = 3000;
        var content = string.Concat(Enumerable.Repeat($"q BI /W 1 /H 1 /BPC 8 /CS {space} ID a EI Q\n", 1000));
        var source = PdfDocument.Open(Shared(pages, content, "/Resources << /ColorSpace << /C1 [/Indexed /DeviceGray 0 <00>] >> >>"));

        Assert.Equal(pages - 1, PdfDocument.Open(PdfEditor.ExtractPages(source, $"1-{pages - 1}")).PageCount);
        Assert.Equal(pages, PdfEditor.Split(source).Count);
    }

    // Each file holds the image again: a logo on every page of a long document passes, thousands of times more than the source do not.
    [Theory]
    [InlineData(1000, true)]
    [InlineData(5000, false)]
    public void A_split_of_pages_that_share_an_image_is_limited_by_the_size_of_its_files(int pages, bool isCopied)
    {
        const int size = 300 * 1024;
        var image = RawPdf.Stream("/Type /XObject /Subtype /Image /Width 640 /Height 480 /ColorSpace /DeviceGray /BitsPerComponent 8", new byte[size]);
        var source = PdfDocument.Open(Shared(pages, "/I Do", "/Resources << /XObject << /I 4 0 R >> >>", image));

        if (isCopied)
        {
            Assert.InRange(PdfEditor.Split(source).Sum(file => file.LongLength), (long)pages * size, long.MaxValue);
        }
        else
        {
            Assert.Contains("MiB together", Assert.Throws<InvalidDataException>(() => PdfEditor.Split(source)).Message, StringComparison.Ordinal);
        }

        Assert.InRange(PdfEditor.ExtractPages(source, $"1-{pages - 1}").Length, size, 10 * size);
    }

    // Each part alone is within the limit of a file.
    [Fact]
    public void A_split_whose_parts_share_too_many_names_is_refused()
    {
        var source = PdfDocument.Open(Shared(1000, string.Concat(Enumerable.Range(0, 25_000).Select(i => $"/{i:x} Do\n")), "/Resources << >>"));

        Assert.Throws<InvalidDataException>(() => PdfEditor.Split(source));
        Assert.Equal(1, PdfDocument.Open(PdfEditor.ExtractPages(source, [1000])).PageCount);
    }

    // A content that ends where an operator does is read once; one that the content of each page ends is read with each.
    [Theory]
    [InlineData("", 399)]
    [InlineData("0 ", 200)]
    public void Hundreds_of_pages_join_a_long_content_to_one_of_their_own(string end, int copied)
    {
        const int pages = 400;
        var kids = string.Concat(Enumerable.Range(4, pages).Select(i => $"{i} 0 R "));
        var source = PdfDocument.Open(RawPdf.Objects(
        [
            "<< /Type /Catalog /Pages 2 0 R >>",
            $"<< /Type /Pages /Kids [{kids}] /Count {pages} >>",
            RawPdf.Stream("", RawPdf.Ascii(string.Concat(Enumerable.Repeat("0 0 9 9 re f\n", 40_000)) + end)),
            .. Enumerable.Range(0, pages).Select(i => $"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 9 9] /Contents [3 0 R {4 + pages + i} 0 R] /Resources << >> >>"),
            .. Enumerable.Range(0, pages).Select(i => RawPdf.Stream("", RawPdf.Ascii($"{i} 0 0 rg"))),
        ]));

        Assert.Equal(copied, PdfDocument.Open(PdfEditor.ExtractPages(source, $"1-{copied}")).PageCount);
        if (copied < pages - 1)
        {
            Assert.Throws<InvalidDataException>(() => PdfEditor.ExtractPages(source, $"1-{pages - 1}"));
        }
    }

    [Fact]
    public void Thousands_of_pages_that_share_thousands_of_notes_are_refused()
    {
        var notes = string.Concat(Enumerable.Repeat("5 0 R ", 8000));
        var source = PdfDocument.Open(Shared(3000, "0 g", "/Resources << >> /Annots 4 0 R", $"[{notes}]", "<< /Type /Annot /Subtype /Link /Rect [0 0 9 9] >>"));

        Assert.Throws<InvalidDataException>(() => PdfEditor.ExtractPages(source, "1-2999"));
    }

    // Each copy of a page once held the numbers of all the others: 10,000 pages asked for twice took all the memory.
    [Theory]
    [InlineData(10_000, 2)]
    [InlineData(10_000, 3)]
    [InlineData(20_000, 2)]
    public void Thousands_of_pages_asked_for_again_take_no_more_than_their_copies(int pages, int times)
    {
        const long each = 16 * 1024;
        var source = PdfDocument.Open(Shared(pages, "0 g", "/Resources << >>"));

        var before = GC.GetAllocatedBytesForCurrentThread();
        var result = PdfEditor.ExtractPages(source, string.Join(',', Enumerable.Repeat("1-", times)));
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.Equal(times * pages, PdfDocument.Open(result).PageCount);
        Assert.InRange(allocated, 0, times * pages * each);
    }

    // About a megabyte whose pages lead to one array of empty dictionaries: each copy of a page has the array again. The work allowed
    // grows with the document, and these copies once took all the memory.
    [Theory]
    [InlineData(150, 200_000, true)]
    [InlineData(150, 300_000, false)]
    public void Pages_that_share_an_array_of_empty_dictionaries_are_not_copied_again_without_end(int pages, int items, bool isMerged)
    {
        const long most = 1L << 30;
        var source = PdfDocument.Open(Shared(pages, "0 g", "/VP 4 0 R", $"[{string.Concat(Enumerable.Repeat("<<>>", items))}]"));
        Assert.Equal(pages, PdfDocument.Open(PdfEditor.Merge(source)).PageCount);
        Assert.Equal(pages, PdfDocument.Open(PdfEditor.ExtractPages(source, "1-")).PageCount);

        var before = GC.GetAllocatedBytesForCurrentThread();
        var refused = Assert.Throws<InvalidDataException>(() => isMerged ? PdfEditor.Merge(source, source) : PdfEditor.ExtractPages(source, "1-,1-"));
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.Contains("asked for too many times", refused.Message, StringComparison.Ordinal);
        Assert.InRange(allocated, 0, most);
    }

    // Documents of text with links, each file with all the pages several times: what is copied again is held for one file only.
    [Theory]
    [InlineData(120, 2, 300, 20)]
    [InlineData(40, 5, 300, 10)]
    [InlineData(40, 2, 1000, 20)]
    [InlineData(12, 2, 3000, 20)]
    public void Many_files_that_each_have_the_pages_several_times_are_made(int files, int times, int pages, int links)
    {
        var note = 6 + pages;
        var source = PdfDocument.Open(RawPdf.Objects(
        [
            "<< /Type /Catalog /Pages 2 0 R >>",
            $"<< /Type /Pages /Kids [{string.Concat(Enumerable.Range(6, pages).Select(i => $"{i} 0 R "))}] /Count {pages} >>",
            RawPdf.Stream("", RawPdf.Ascii("BT /F1 9 Tf (words) Tj ET")),
            "<< /Font << /F1 5 0 R >> >>",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>",
            .. Enumerable.Range(0, pages).Select(i => $"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 99 99] /Contents 3 0 R /Resources 4 0 R /Annots [{string.Concat(Enumerable.Range(note + (i * links), links).Select(n => $"{n} 0 R "))}] >>"),
            .. Enumerable.Range(0, pages * links).Select(i => $"<< /Type /Annot /Subtype /Link /Rect [0 0 9 9] /Border [0 0 0] /F 4 /A << /Type /Action /S /URI /URI (https://example.org/{i}) >> >>"),
        ]));
        var range = string.Join(',', Enumerable.Repeat("1-", times));

        var made = PdfEditor.SplitByRanges(source, Enumerable.Repeat(range, files));

        Assert.Equal(files, made.Count);
        Assert.All(made, file => Assert.Equal(made[0].Length, file.Length));
        Assert.Equal(times * pages, PdfDocument.Open(made[^1]).PageCount);
    }

    // The bytes of the name are six times as many in the file: counted only when copied, two gigabytes of it were written.
    [Fact]
    public void A_page_asked_for_again_with_a_name_that_is_longer_once_written_is_refused()
    {
        var name = new string('\u00e9', 1_000_000);
        var source = PdfDocument.Open(Shared(1, "0 g", "/VP 4 0 R", $"[/{name}]"));

        Assert.Contains("MiB together", Assert.Throws<InvalidDataException>(() => PdfEditor.ExtractPages(source, Enumerable.Repeat(1, 450))).Message, StringComparison.Ordinal);
    }

    // A document of pages that share the content 3; the objects given start at 4.
    private static byte[] Shared(int pages, string content, string page, params object[] objects) => RawPdf.Objects(
    [
        "<< /Type /Catalog /Pages 2 0 R >>",
        $"<< /Type /Pages /Kids [{string.Concat(Enumerable.Range(4 + objects.Length, pages).Select(i => $"{i} 0 R "))}] /Count {pages} >>",
        RawPdf.Stream("", RawPdf.Ascii(content)),
        .. objects,
        .. Enumerable.Repeat($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 9 9] /Contents 3 0 R {page} >>", pages),
    ]);

    // A document of two pages, 3 and the last object; the objects given start at 5. Returns the first page alone.
    private static byte[] First(object[] objects, string content, string page) => PdfEditor.ExtractPages(PdfDocument.Open(RawPdf.Objects(
    [
        "<< /Type /Catalog /Pages 2 0 R >>",
        $"<< /Type /Pages /Kids [3 0 R {5 + objects.Length} 0 R] /Count 2 >>",
        $"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 9 9] /Contents 4 0 R {page} >>",
        RawPdf.Stream("", RawPdf.Ascii(content)),
        .. objects,
        "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 9 9] >>",
    ])), [1]);
}
