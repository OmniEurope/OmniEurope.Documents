// SPDX-License-Identifier: EUPL-1.2
using LyraEuropa.Documents.Pdf;
using LyraEuropa.Documents.Pdf.Editing;
using LyraEuropa.Documents.Pdf.Objects;

namespace LyraEuropa.Documents.Tests.Pdf;

/// <summary>What copying pages costs is counted, not timed: nothing for what is read once, and each lookup, reading or note
/// that the pages or the parts of a document make happen again.</summary>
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

    [Theory]
    [InlineData(1)]
    [InlineData(Pages)]
    public void A_content_read_for_the_first_time_costs_nothing(int pagesPerPart) =>
        Assert.InRange(Spent(Document(i => $"/Contents {53 + i} 0 R /Resources << >>", _ => Drawn(Names)), pagesPerPart), 0, 3 * Pages);

    [Theory]
    [InlineData(1)]
    [InlineData(Pages)]
    public void A_content_pages_share_costs_its_names_for_each_page_but_the_first(int pagesPerPart) =>
        Assert.InRange(Spent(Document(_ => "/Contents 53 0 R /Resources << >>", null, RawPdf.Stream("", RawPdf.Ascii(Drawn(Names)))), pagesPerPart), (Pages - 1) * Names, (Pages - 1) * (Names + 5));

    // Each part reads the form again from nothing, but its images rest on one colour space.
    [Fact]
    public void The_inline_images_of_a_shared_form_cost_one_name()
    {
        var images = string.Concat(Enumerable.Repeat("BI /W 1 /H 1 /BPC 8 /CS /G ID a EI\n", 5000));

        Assert.InRange(Spent(Document(_ => "/Resources << /XObject << /F 53 0 R >> >> /Contents 54 0 R", null, RawPdf.Stream(Form, RawPdf.Ascii(images)), RawPdf.Stream("", RawPdf.Ascii("/F Do")))), Pages - 1, 10 * Pages);
    }

    [Fact]
    public void A_content_joined_to_another_one_costs_what_is_read_again()
    {
        var shared = string.Concat(Enumerable.Repeat("0 0 9 9 re f\n", 800));

        var spent = Spent(Document(i => $"/Contents [53 0 R {54 + i} 0 R] /Resources << >>", i => $"{i} 0 0 rg", RawPdf.Stream("", RawPdf.Ascii(shared))));

        Assert.InRange(spent, (Pages - 1) * (shared.Length / 8), (Pages - 1) * ((shared.Length / 8) + 5));
    }

    // Each part looks for the fields above them, then each page for what they draw.
    [Theory]
    [InlineData(1, 2)]
    [InlineData(Pages, 1)]
    public void The_notes_pages_share_cost_each_time(int pagesPerPart, int times)
    {
        var notes = string.Concat(Enumerable.Repeat("54 0 R ", Names));

        var spent = Spent(Document(_ => "/Annots 53 0 R", null, $"[{notes}]", "<< /Type /Annot /Subtype /Link /Rect [0 0 9 9] >>"), pagesPerPart);

        Assert.InRange(spent, times * Pages * Names, times * Pages * (Names + 10));
    }

    [Fact]
    public void The_states_of_the_appearance_notes_share_cost_each_time()
    {
        var states = string.Concat(Enumerable.Range(0, Names).Select(i => $"/S{i} 54 0 R "));

        Assert.InRange(Spent(Document(_ => "/Annots [<< /Type /Annot /Subtype /Widget /Rect [0 0 9 9] /AP << /N 53 0 R >> >>] /Resources << >>", null, $"<< {states} >>", RawPdf.Stream(Form, RawPdf.Ascii("f")))),
            Pages * Names, 3 * Pages * Names);
    }

    [Fact]
    public void The_fields_above_the_note_of_a_page_and_the_text_they_write_with_cost_each_time()
    {
        var chain = Enumerable.Range(0, Names).Select(i => i == Names - 1 ? $"<< /T (f) /DA (/F 9 Tf {new string(' ', 8 * Names)}) >>" : $"<< /T (f) /Parent {54 + i} 0 R >>").ToArray<object>();
        var document = PdfDocument.Open(RawPdf.Objects(
        [
            $"<< /Type /Catalog /Pages 2 0 R /AcroForm << /Fields [{53 + Names - 1} 0 R] >> >>",
            $"<< /Type /Pages /Kids [{string.Concat(Enumerable.Range(3, Pages).Select(i => $"{i} 0 R "))}] /Count {Pages} >>",
            .. Enumerable.Repeat("<< /Type /Page /Parent 2 0 R /MediaBox [0 0 9 9] /Annots [<< /Type /Annot /Subtype /Widget /Rect [0 0 9 9] /Parent 53 0 R >>] >>", Pages),
            .. chain,
        ]));

        Assert.InRange(Spent(document), 2 * Pages * Names, 3 * Pages * Names);
    }

    // The encoding of the font is read once for all the parts.
    [Fact]
    public void The_glyphs_of_a_font_cost_what_each_part_shows()
    {
        var glyphs = string.Concat(Enumerable.Range(0, Names).Select(i => $"/g{i} 54 0 R "));
        var document = Document(i => $"/Contents {55 + i} 0 R /Resources << /Font << /T3 53 0 R >> >>", _ => "/T3 9 Tf <00> Tj",
            $"<< /Type /Font /Subtype /Type3 /FontBBox [0 0 9 9] /FontMatrix [1 0 0 1 0 0] /CharProcs << {glyphs} >> /Encoding << /Differences [0 /g7] >> >>", RawPdf.Stream("", RawPdf.Ascii("9 0 d0 0 0 9 9 re f")));

        Assert.InRange(Spent(document), Names, Names + (10 * Pages));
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
    public void The_budget_grows_with_the_pages_the_caller_asks_for_again()
    {
        CopyBudget.For(30, 10).Count(3L * CopyBudget.MaxPerCall);
        Assert.Throws<InvalidDataException>(() => CopyBudget.For(30, 10).Count((3L * CopyBudget.MaxPerCall) + 1));
        Assert.Throws<InvalidDataException>(() => CopyBudget.For(5, 10).Count(CopyBudget.MaxPerCall + 1L));
    }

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
