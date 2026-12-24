// SPDX-License-Identifier: EUPL-1.2
using LyraEuropa.Documents.Pdf;
using LyraEuropa.Documents.Pdf.Editing;
using LyraEuropa.Documents.Pdf.Forms;
using LyraEuropa.Documents.Pdf.Objects;
using LyraEuropa.Documents.Pdf.Reading;

namespace LyraEuropa.Documents.Tests.Pdf;

/// <summary>A page asked for several times in one file: each copy is a page of its own, its links lead where those of the first
/// copy lead, and what the copies cost together is limited.</summary>
public sealed class PdfPageRepeatTests
{
    private const int Pages = 4;

    // Pages 3 to 6, each with a link to every page of the document, itself included, in the note, in an action, and through an
    // object of its own that the pages share. The boxes tell the pages apart.
    private static PdfDocument Linked(int width = 100) => PdfDocument.Open(RawPdf.Objects(
    [
        "<< /Type /Catalog /Pages 2 0 R >>",
        "<< /Type /Pages /Kids [3 0 R 4 0 R 5 0 R 6 0 R] /Count 4 >>",
        .. Enumerable.Range(0, Pages).Select(i => $"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 {width + i} 99] /Annots [{string.Concat(Enumerable.Range(0, Pages).Select(Links))}] >>"),
        .. Enumerable.Range(0, Pages).Select(i => $"[{3 + i} 0 R /Fit]"),
    ]));

    private static string Links(int to) =>
        $"<< /Type /Annot /Subtype /Link /Rect [0 0 9 9] /Dest [{3 + to} 0 R /Fit] >> << /Type /Annot /Subtype /Link /Rect [0 0 9 9] /A << /S /GoTo /D [{3 + to} 0 R /Fit] >> >> << /Type /Annot /Subtype /Link /Rect [0 0 9 9] /Dest {7 + to} 0 R >> ";

    // The numbers, from 1, of the pages of a file that the links of each page lead to; 0 for none.
    private static List<int[]> Targets(byte[] file)
    {
        var result = PdfDocument.Open(file);
        var store = result.Store;
        var numbers = result.Pages.ToDictionary(p => p.Reference!.Number, p => p.Number);
        return result.Pages.Select(page => store.Get<PdfArray>(page.Dictionary, "Annots")!.Items.Select(note =>
        {
            var link = (PdfDictionary)store.Resolve(note)!;
            var destination = store.Get<PdfArray>(link, "Dest") ?? store.Get<PdfArray>(store.Get<PdfDictionary>(link, "A"), "D")!;
            return destination[0] is PdfReference to ? numbers[to.Number] : 0;
        }).ToArray()).ToList();
    }

    // Where they must lead: to the copy itself for a link of a page to itself, otherwise to the first copy, or nowhere.
    private static IEnumerable<int[]> Expected(int[] asked) => asked.Select((from, at) =>
        Enumerable.Range(1, Pages).SelectMany(to => Enumerable.Repeat(to == from ? at + 1 : Array.IndexOf(asked, to) + 1, 3)).ToArray());

    [Theory]
    [InlineData(1, 1)]
    [InlineData(1, 1, 2)]
    [InlineData(1, 2, 1, 2)]
    [InlineData(2, 1, 1, 3, 2, 2, 1)]
    [InlineData(1, 2, 3, 4, 1, 2, 3, 4, 1, 2, 3, 4)]
    [InlineData(4, 4, 4)]
    public void The_links_of_every_copy_lead_to_itself_or_to_the_first_copy_of_the_others(params int[] asked)
    {
        var file = PdfEditor.ExtractPages(Linked(), asked);

        Assert.Equal(asked.Select(n => 99.0 + n), PdfDocument.Open(file).Pages.Select(p => p.MediaBox.Width));
        Assert.Equal(Expected(asked), Targets(file));
        var store = PdfDocument.Open(file).Store;
        Assert.Equal(asked.Length, store.ObjectNumbers.Count(n => store.Resolve(new PdfReference(n, 0)) is PdfDictionary d && d["Type"] is PdfName { Value: "Page" }));
    }

    // The two documents give their objects the same numbers.
    [Fact]
    public void The_links_of_a_document_merged_again_lead_to_its_own_pages()
    {
        var (first, second) = (Linked(), Linked(200));

        var file = PdfEditor.Merge(first, second, first);

        int[] all = [1, 2, 3, 4];
        Assert.Equal([100, 101, 102, 103, 200, 201, 202, 203, 100, 101, 102, 103], PdfDocument.Open(file).Pages.Select(p => (int)p.MediaBox.Width));
        Assert.Equal([.. Expected(all), .. Expected(all).Select(links => links.Select(to => to + 4).ToArray()), .. Expected([1, 2, 3, 4, 1, 2, 3, 4]).Skip(4).Select(links => links.Select(to => to > 4 ? to + 4 : to).ToArray())], Targets(file));
    }

    // A tree of fields with a widget on each page: the copies of a page have fields of their own, with their own widgets.
    private static PdfDocument Fielded(int pages) => PdfDocument.Open(RawPdf.Objects(
    [
        $"<< /Type /Catalog /Pages 2 0 R /AcroForm << /Fields [3 0 R {string.Concat(Enumerable.Range(4 + (2 * pages), pages).Select(i => $"{i} 0 R "))}] >> >>",
        $"<< /Type /Pages /Kids [{string.Concat(Enumerable.Range(4, pages).Select(i => $"{i} 0 R "))}] /Count {pages} >>",
        $"<< /T (root) /FT /Tx /Kids [{string.Concat(Enumerable.Range(4 + pages, pages).Select(i => $"{i} 0 R "))}] >>",
        .. Enumerable.Range(0, pages).Select(i => $"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 9 9] /Annots [{4 + pages + i} 0 R {4 + (2 * pages) + i} 0 R] >>"),
        .. Enumerable.Range(0, pages).Select(i => $"<< /Type /Annot /Subtype /Widget /Rect [0 0 9 9] /T (k{i}) /Parent 3 0 R /P {4 + i} 0 R >>"),
        .. Enumerable.Range(0, pages).Select(i => $"<< /Type /Annot /Subtype /Widget /Rect [0 0 9 9] /FT /Tx /T (f{i}) /P {4 + i} 0 R >>"),
    ]));

    [Theory]
    [InlineData(3)]
    [InlineData(70)]
    public void The_copies_of_a_page_have_their_own_fields_and_no_widget_of_other_pages(int pages)
    {
        var file = PdfEditor.ExtractPages(Fielded(pages), "1-,1-2");

        var result = PdfDocument.Open(file);
        var store = result.Store;
        var shown = result.Pages.SelectMany(p => store.Get<PdfArray>(p.Dictionary, "Annots")!.Items.Cast<PdfReference>().Select(n => n.Number)).ToList();
        var widgets = store.ObjectNumbers.Where(n => store.Resolve(new PdfReference(n, 0)) is PdfDictionary d && d["Subtype"] is PdfName { Value: "Widget" });
        Assert.Equal(2 * (pages + 2), shown.Distinct().Count());
        Assert.Equal(shown.Order(), widgets.Order());
        Assert.Equal(shown.Order(), PdfFields(store, store.Get<PdfArray>(store.Get<PdfDictionary>(store.Catalog, "AcroForm"), "Fields")!).Order());
        Assert.Equal([1, pages + 1], PdfForm.Read(result).Where(f => f.Name == "f0").SelectMany(f => f.Widgets).Select(w => w.PageNumber).Order());
    }

    private static IEnumerable<int> PdfFields(PdfObjectStore store, PdfArray fields) => fields.Items.Cast<PdfReference>().SelectMany(reference =>
        store.Get<PdfArray>((PdfDictionary)store.Resolve(reference)!, "Kids") is { } kids ? PdfFields(store, kids) : [reference.Number]);

    private static PdfDocument Many(int pages, string page = "") => PdfDocument.Open(RawPdf.Objects(
    [
        "<< /Type /Catalog /Pages 2 0 R >>",
        $"<< /Type /Pages /Kids [{string.Concat(Enumerable.Range(3, pages).Select(i => $"{i} 0 R "))}] /Count {pages} >>",
        .. Enumerable.Repeat($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 9 9] {page} >>", pages),
    ]));

    private static long Allocated(Func<byte[]> copy, int pages)
    {
        var before = GC.GetAllocatedBytesForCurrentThread();
        var file = copy();
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(pages, PdfDocument.Open(file).PageCount);
        return allocated;
    }

    // What a copy allocates does not depend on how many other pages there are: what is allocated grows as the pages asked for do.
    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public void Thousands_of_pages_asked_for_again_allocate_for_themselves_only(int times)
    {
        const int pages = 3000;
        const int each = 16 * 1024;
        var document = Many(pages);
        var ranges = string.Join(',', Enumerable.Repeat("1-", times));

        Assert.InRange(Allocated(() => PdfEditor.ExtractPages(document, ranges), times * pages), 0, times * pages * each);
        Assert.InRange(Allocated(() => PdfEditor.Merge(Enumerable.Repeat(document, times)), times * pages), 0, times * pages * each);
    }

    private const string Asked = "asked for";
    private const string Shared = "share";

    // One page alone shares nothing: the message speaks of the times it is asked for.
    [Fact]
    public void A_page_asked_for_too_many_times_is_refused_for_that_reason()
    {
        var document = Many(1);

        var refused = Assert.Throws<InvalidDataException>(() => PdfEditor.ExtractPages(document, Enumerable.Repeat(1, 700_000)));

        Assert.Contains(Asked, refused.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(Shared, refused.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_page_with_an_image_asked_for_too_many_times_is_refused_for_that_reason(bool isMerged)
    {
        var document = PdfDocument.Open(RawPdf.Page("/I Do", "/XObject << /I 5 0 R >>", "", RawPdf.Stream("/Type /XObject /Subtype /Image /Width 1000 /Height 1000 /ColorSpace /DeviceGray /BitsPerComponent 8", new byte[1_000_000])));

        var refused = Assert.Throws<InvalidDataException>(() => isMerged ? PdfEditor.Merge(Enumerable.Repeat(document, 600)) : PdfEditor.ExtractPages(document, Enumerable.Repeat(1, 600)));

        Assert.Contains("MiB together", refused.Message, StringComparison.Ordinal);
        Assert.Contains(Asked, refused.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(Shared, refused.Message, StringComparison.Ordinal);
    }

    // Each page leads to an object of all the others: each copy goes through all of them, whatever the numbers of the pages.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void What_every_copy_still_goes_through_is_counted(bool isMerged)
    {
        const int pages = 1500;
        var document = PdfDocument.Open(RawPdf.Objects(
        [
            "<< /Type /Catalog /Pages 2 0 R >>",
            $"<< /Type /Pages /Kids [{string.Concat(Enumerable.Range(3, pages).Select(i => $"{i} 0 R "))}] /Count {pages} >>",
            .. Enumerable.Range(0, pages).Select(i => $"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 9 9] /AA << /O {3 + pages + i} 0 R >> >>"),
            .. Enumerable.Range(0, pages).Select(i => $"<< /S /GoTo /D [{3 + i} 0 R /Fit] /Next {3 + pages + ((i + 1) % pages)} 0 R >>"),
        ]));

        Assert.Equal(pages, PdfDocument.Open(isMerged ? PdfEditor.Merge(document) : PdfEditor.ExtractPages(document, "1-")).PageCount);
        Assert.Contains(Asked, Assert.Throws<InvalidDataException>(() => isMerged ? PdfEditor.Merge(document, document) : PdfEditor.ExtractPages(document, "1-,1-")).Message, StringComparison.Ordinal);
    }

    // The copies of a page are all held until their file is written; pages asked for in several files are not.
    [Fact]
    public void Pages_asked_for_again_in_the_same_file_allow_no_more_work_nor_bytes()
    {
        CopyBudget.For(30, 10, 0, 20).Count(CopyBudget.MaxPerCall);
        CopyBudget.For(30, 10, 0, 10).Count(2L * CopyBudget.MaxPerCall);
        Assert.Throws<InvalidDataException>(() => CopyBudget.For(30, 10, 0, 20).Count(CopyBudget.MaxPerCall + 1L));
        Assert.Throws<InvalidDataException>(() => CopyBudget.For(30, 10, 0, 10).Count((2L * CopyBudget.MaxPerCall) + 1));
        CopyBudget.For(30, 10, 1000, 20).Finish(CopyBudget.MaxOutput + (CopyBudget.OutputPerByte * 1000));
        Assert.Throws<InvalidDataException>(() => CopyBudget.For(30, 10, 1000, 20).Finish(CopyBudget.MaxOutput + (CopyBudget.OutputPerByte * 1000) + 1));

        var budget = new CopyBudget();
        budget.Repeat(100);
        Assert.Equal(100 * CopyBudget.StepsPerRepeat, budget.Spent);
    }
}
