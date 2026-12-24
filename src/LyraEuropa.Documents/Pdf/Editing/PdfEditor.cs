// SPDX-License-Identifier: EUPL-1.2
using System.Globalization;
using LyraEuropa.Documents.Pdf.Objects;
using LyraEuropa.Documents.Pdf.Reading;
using LyraEuropa.Documents.Pdf.Writing;

namespace LyraEuropa.Documents.Pdf.Editing;

/// <summary>
/// Page-level operations that produce a new PDF: merge, extract (in any order, so also reorder),
/// split, remove, rotate. Pages keep their content, resources, annotations and inherited attributes;
/// document-level structures that name pages (outline, forms, tagged structure) are not carried over, but for the
/// form fields shown on the pages a file made of some of them keeps. The order the values of these fields are calculated in (<c>/CO</c>)
/// and what the form says of its signatures (<c>/SigFlags</c>) are not kept.
/// A file made of some pages of a document (<see cref="ExtractPages(PdfDocument, IEnumerable{int})"/>, <see cref="RemovePages"/>,
/// <see cref="Split"/>, <see cref="SplitByRanges"/>) holds only what these pages use: no resource, note, field, value or
/// attached file of the others. What a page kept shares stays whole: a font (its letters, not the texts that use it), a
/// field shown on several pages (its name and value), and all the resources, its own and those of what draws it, of a content
/// that cannot be read with certainty: damaged data, a string, an array, a dictionary or an inline image whose end is missing
/// or doubtful, too deep a nesting. A content whose own resources lack a name keeps what this name leads to in those of
/// everything that draws it, as viewers may look there.
/// The title, author and other information of the document are kept.
/// The work of such a call is limited, as a small file can ask for hours of it: see <see cref="Split"/>. The limit grows with the
/// size of the document. The size of the new files is limited too, all those of a call together: a font or an image that all pages
/// share is in each of them.
/// The output is encrypted only by <see cref="Encrypt"/>.
/// </summary>
public static class PdfEditor
{
    /// <summary>Concatenates the pages of <paramref name="documents"/>; metadata comes from the first.</summary>
    /// <exception cref="InvalidDataException">A document is given several times, and what is copied again takes more steps, or the new
    /// file more bytes, than <see cref="Split"/> allows, or more memory than <see cref="ExtractPages(PdfDocument, IEnumerable{int})"/> does. Without
    /// such a repetition there is no limit: opened again for each copy (<see cref="PdfDocument.Open(byte[], string?)"/>), it is another
    /// document, and what its pages share is written once for each.</exception>
    public static byte[] Merge(params IEnumerable<PdfDocument> documents)
    {
        ArgumentNullException.ThrowIfNull(documents);
        var list = documents.ToList();
        if (list.Count == 0)
        {
            throw new ArgumentException("Nothing to merge.", nameof(documents));
        }

        // Documents are copied whole, whatever it costs; what is copied again, of those given several times, is counted.
        var sources = list.Distinct().ToList();
        var pages = list.Sum(d => d.PageCount);
        var repeated = pages - sources.Sum(d => d.PageCount);
        var budget = repeated == 0 ? null : CopyBudget.For(pages, pages - repeated, sources.Sum(d => d.Store.FileLength), repeated);
        budget?.Repeat(repeated);
        return Build(list.SelectMany(d => d.Pages.Select(p => (p, (int?)null))).ToList(), list[0], budget: budget);
    }

    /// <summary>A new PDF with the given 1-based pages, in the given order (pages may repeat).</summary>
    /// <exception cref="InvalidDataException">Copying the pages takes more steps, or more bytes, than <see cref="Split"/> allows, or more than two
    /// million lookups of the names of contents in the resources of others: thousands of pages, each with resources of its own,
    /// draw the same contents, which name hundreds of resources. Fewer pages at a time can work. A page that repeats is copied each
    /// time with all it shows, and takes 32 steps more; it allows no more steps nor bytes, and the objects copied again may take 384 MiB of
    /// memory, whatever the size of the document, so that asking for it fewer times can work. So can <see cref="Merge"/>, given a file of
    /// the pages opened again for each copy.</exception>
    public static byte[] ExtractPages(PdfDocument document, IEnumerable<int> pageNumbers)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(pageNumbers);
        return Extract(document, [pageNumbers.Select(document.GetPage).ToList()])[0];
    }

    // One file for each list of pages, all within one budget.
    private static List<byte[]> Extract(PdfDocument document, List<List<PdfPage>> parts, CopyBudget? budget = null)
    {
        static int Repeated(List<PdfPage> pages) => pages.Count - pages.Distinct().Count();
        budget ??= CopyBudget.For(parts.Sum(p => p.Count), document.PageCount, document.Store.FileLength, parts.Sum(Repeated));
        var survey = new PageSurvey(document, budget);
        using var buffer = new MemoryStream();
        return parts.ConvertAll(pages =>
        {
            budget.Repeat(Repeated(pages));
            return Build(pages.ConvertAll(p => (p, (int?)null)), document, selection: new PageSelection(survey, pages), buffer: buffer, budget: budget);
        });
    }

    /// <summary>A new PDF with the pages of a range expression such as <c>1-3,5,8-</c>.</summary>
    public static byte[] ExtractPages(PdfDocument document, string ranges) => ExtractPages(document, PageRanges.Parse(ranges, document.PageCount));

    /// <summary>One PDF per group of <paramref name="pagesPerPart"/> pages.</summary>
    /// <exception cref="InvalidDataException">All the parts together take more than twenty million steps, and sixteen more for each
    /// byte of the document. A step is an item of an array or an entry of a dictionary gone through, copied or not; a name of a
    /// content, for each part that uses it; eight bytes given by each filter of a stream read, eight words of a content or eight
    /// references followed; or 64 bytes of strings and streams copied. Each object of a new file takes eight. Or one part takes more lookups than
    /// <see cref="ExtractPages(PdfDocument, IEnumerable{int})"/> allows. Only what many pages share, or data that unpack to
    /// hundreds of times their size, can take so many; fewer pages at a time can work. Or all the parts together take more than
    /// 512 MiB, and four bytes more for each byte of the document: they are returned in memory, and each holds again the images and
    /// fonts its pages share with others. Fewer pages at a time, or more pages in each part, can then work.</exception>
    public static IReadOnlyList<byte[]> Split(PdfDocument document, int pagesPerPart = 1)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentOutOfRangeException.ThrowIfLessThan(pagesPerPart, 1);
        return SplitWithin(document, pagesPerPart, null);
    }

    /// <summary>Splits a document within <paramref name="budget"/>, that of any call when null.</summary>
    internal static IReadOnlyList<byte[]> SplitWithin(PdfDocument document, int pagesPerPart, CopyBudget? budget) =>
        Extract(document, document.Pages.Chunk(pagesPerPart).Select(pages => pages.ToList()).ToList(), budget);

    /// <summary>One PDF per range expression (<c>"1-2", "3-"</c>).</summary>
    /// <exception cref="InvalidDataException">The parts take more lookups, steps or bytes than <see cref="Split"/> allows; ranges
    /// that overlap are allowed as many more steps, and bytes for each byte of the document, as they go through it. Or a range asks for
    /// the same pages several times (<c>"1-,1-"</c>), and the objects copied again for it take more than 384 MiB of memory: this limit is that of
    /// <see cref="ExtractPages(PdfDocument, IEnumerable{int})"/>, for each part and not for all together, as they are made one after the other.</exception>
    public static IReadOnlyList<byte[]> SplitByRanges(PdfDocument document, params IEnumerable<string> ranges)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(ranges);
        return Extract(document, ranges.Select(r => PageRanges.Parse(r, document.PageCount).Select(document.GetPage).ToList()).ToList());
    }

    /// <summary>A new PDF without the given 1-based pages.</summary>
    public static byte[] RemovePages(PdfDocument document, IEnumerable<int> pageNumbers)
    {
        ArgumentNullException.ThrowIfNull(document);
        var removed = pageNumbers.ToHashSet();
        var kept = Enumerable.Range(1, document.PageCount).Where(n => !removed.Contains(n)).ToList();
        if (kept.Count == 0)
        {
            throw new ArgumentException("A PDF cannot be left without pages.", nameof(pageNumbers));
        }

        return ExtractPages(document, kept);
    }

    /// <summary>A new PDF where the given pages are turned by <paramref name="degrees"/> (a multiple of 90, clockwise).</summary>
    public static byte[] RotatePages(PdfDocument document, IEnumerable<int> pageNumbers, int degrees)
    {
        ArgumentNullException.ThrowIfNull(document);
        if (degrees % 90 != 0)
        {
            throw new ArgumentException("Rotation must be a multiple of 90 degrees.", nameof(degrees));
        }

        var turned = pageNumbers.ToHashSet();
        return Build(document.Pages.Select(p => (p, turned.Contains(p.Number) ? (int?)((((p.Rotation + degrees) % 360) + 360) % 360) : null)).ToList(), document);
    }

    /// <summary>A copy of every page encrypted with AES-256 (<see cref="PdfEncryption"/>), the metadata kept.</summary>
    /// <exception cref="ArgumentException">A password SASLprep refuses, or an empty owner password.</exception>
    public static byte[] Encrypt(PdfDocument document, PdfEncryption encryption)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(encryption);
        return Build(document.Pages.Select(p => (p, (int?)null)).ToList(), document, PdfEncryptor.Create(encryption));
    }

    private static byte[] Build(List<(PdfPage Page, int? Rotate)> pages, PdfDocument metadataSource, PdfEncryptor? encryptor = null, PageSelection? selection = null, MemoryStream? buffer = null, CopyBudget? budget = null)
    {
        var table = new PdfObjectTable { WhenAdded = budget is null ? null : () => budget.AddObject(isFree: selection is null) };
        var catalog = table.Reserve();
        var tree = table.Reserve();
        var copier = Copier(table, selection);
        var bySource = pages.GroupBy(p => p.Page.Store).ToDictionary(g => g.Key, g => (ISet<int>)g.Select(x => x.Page.Reference?.Number ?? -1).ToHashSet());
        var numbers = new Dictionary<(PdfObjectStore, int), PdfReference>();
        foreach (var (page, _) in pages)
        {
            if (copier.Reserve(page) is { } copy)
            {
                numbers[NumberOf(page)] = copy;
            }
        }

        var kids = new List<PdfObject>();
        var copied = new HashSet<PdfPage>();
        var fields = new List<PdfObject>();
        foreach (var (page, rotate) in pages)
        {
            if (copied.Add(page))
            {
                kids.Add(copier.CopyPage(page, tree, bySource[page.Store], rotate));
                continue;
            }

            // A page used twice must be two page objects; the links of the second lead to the same pages as those of the first, and what
            // names a field of another page, to that field. Its fields are copied at once: what copies a page again is not kept.
            budget!.IsRepeating = true;
            var again = Copier(table, selection);
            again.Repeat(page, NumberOf(page), numbers, copier, selection?.Objects ?? new CountedObjects(page.Store, budget));
            kids.Add(again.CopyPage(page, tree, bySource[page.Store], rotate));
            fields.AddRange(again.CopyOwnFields());
            budget.IsRepeating = false;
        }

        var form = Form(copier, fields);
        copier.CopyPending();
        table.Set(tree, new PdfDictionary().SetName("Type", "Pages").Set("Kids", new PdfArray(kids)).SetNumber("Count", kids.Count));
        table.Set(catalog, new PdfDictionary().SetName("Type", "Catalog").Set("Pages", tree).Set("AcroForm", form));

        return Write(table, catalog, metadataSource, encryptor, buffer, budget);
    }

    // -1, which no object has, for a page no reference leads to.
    private static (PdfObjectStore, int) NumberOf(PdfPage page) => (page.Store, page.Reference?.Number ?? -1);

    private static byte[] Write(PdfObjectTable table, PdfReference catalog, PdfDocument metadataSource, PdfEncryptor? encryptor, MemoryStream? buffer, CopyBudget? budget)
    {
        // Written again in each file.
        var information = Information(metadataSource.Information);
        budget?.Read(information.Entries.Sum(e => ((PdfString)e.Value).Bytes.LongLength));
        using var own = buffer is null ? new MemoryStream() : null;
        var output = buffer ?? own!;

        // A large file is not copied again and again while the buffer grows: there is room for its strings and streams, and some for the rest.
        var data = budget?.Copied ?? 0;
        output.Capacity = (int)Math.Clamp(data + (data / 16) + 1024, output.Capacity, Array.MaxLength);
        var file = table.ToArray(output, catalog, table.Add(information), encryptor, budget is null ? null : budget.Check);
        budget?.Finish(file.LongLength);
        return file;
    }

    // A page taken twice has its fields twice, under the same names: those of its other copies come last.
    private static PdfDictionary? Form(PdfObjectCopier copier, List<PdfObject> repeated)
    {
        var form = copier.CopyForm();
        (form?["Fields"] as PdfArray)?.Items.AddRange(repeated);
        return form;
    }

    private static PdfObjectCopier Copier(PdfObjectTable table, PageSelection? selection)
    {
        var copier = new PdfObjectCopier(table);
        if (selection is not null)
        {
            copier.Limit(selection);
        }

        return copier;
    }

    /// <summary>The producer of a file rewritten from an existing PDF: its own producer followed by the library's name,
    /// added once (a file rewritten twice does not repeat it), or the library's name alone (see <see cref="PdfInformation"/>).</summary>
    internal static string Producer(string? source) =>
        string.IsNullOrEmpty(source) ? LibraryName
        : source.EndsWith(LibraryName, StringComparison.Ordinal) ? source
        : source + "; " + LibraryName;

    internal const string LibraryName = "LyraEuropa.Documents";

    internal static PdfDictionary Information(PdfInformation information)
    {
        var info = new PdfDictionary();
        void Text(string key, string? value)
        {
            if (!string.IsNullOrEmpty(value))
            {
                info.Set(key, PdfString.FromText(value));
            }
        }

        Text("Title", information.Title);
        Text("Author", information.Author);
        Text("Subject", information.Subject);
        Text("Keywords", information.Keywords);
        Text("Creator", information.Creator);
        Text("Producer", Producer(information.Producer));
        // Both dates are those of the source: the copy keeps the document's own history.
        Date("CreationDate", information.CreationDate);
        Date("ModDate", information.ModificationDate);
        return info;

        void Date(string key, DateTimeOffset? value)
        {
            if (value is { } date)
            {
                var sign = date.Offset < TimeSpan.Zero ? '-' : '+';
                info.Set(key, PdfString.FromText(FormattableString.Invariant($"D:{date:yyyyMMddHHmmss}{sign}{Math.Abs(date.Offset.Hours):00}'{Math.Abs(date.Offset.Minutes):00}'")));
            }
        }
    }
}

/// <summary>Page range expressions: <c>1-3,5,8-</c> (open ends run to the last page).</summary>
public static class PageRanges
{
    /// <summary>The page numbers of <paramref name="expression"/> in order.</summary>
    /// <exception cref="FormatException">Malformed expression or a page outside 1..<paramref name="pageCount"/>.</exception>
    public static IReadOnlyList<int> Parse(string expression, int pageCount)
    {
        ArgumentNullException.ThrowIfNull(expression);
        var pages = new List<int>();
        foreach (var part in expression.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var dash = part.IndexOf('-');
            var first = dash == 0 ? 1 : Number(dash < 0 ? part : part[..dash], pageCount);
            var last = dash < 0 ? first : dash == part.Length - 1 ? pageCount : Number(part[(dash + 1)..], pageCount);
            if (first > last)
            {
                throw new FormatException($"Range '{part}' is reversed.");
            }

            pages.AddRange(Enumerable.Range(first, last - first + 1));
        }

        return pages.Count > 0 ? pages : throw new FormatException("The range expression selects no page.");
    }

    private static int Number(string text, int pageCount) =>
        int.TryParse(text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n >= 1 && n <= pageCount
            ? n
            : throw new FormatException($"'{text}' is not a page between 1 and {pageCount}.");
}
