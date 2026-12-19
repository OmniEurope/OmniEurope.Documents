// SPDX-License-Identifier: EUPL-1.2
using LyraEuropa.Documents.Internal;
using LyraEuropa.Documents.Pdf.Objects;
using LyraEuropa.Documents.Pdf.Text;
using LyraEuropa.Documents.Pdf.Writing;

namespace LyraEuropa.Documents.Pdf.Editing;

/// <summary>An area to redact: a 1-based page and a rectangle in that page's user space (the coordinates of
/// <see cref="PdfLetter.BoundingBox"/> and <see cref="PdfPageImage.Bounds"/>).</summary>
public sealed record PdfRedaction(int PageNumber, PdfRectangle Area);

/// <summary>Options of <see cref="PdfRedactor"/>.</summary>
public sealed record PdfRedactionOptions
{
    /// <summary>The colour the areas are painted with, and that redacted pixels take; black by default.</summary>
    public PdfColor Fill { get; init; } = PdfColor.Black;

    /// <summary>Also drop the document information (only the producer is written: the library's name, the source's
    /// producer being metadata too) and the pages' XMP metadata. Otherwise the information is kept and the producer
    /// follows the rule of <see cref="PdfInformation"/>.</summary>
    public bool RemoveMetadata { get; init; }
}

/// <summary>What a redaction removed: glyphs (with their text, for an audit), images dropped or redrawn, annotations,
/// and what it could only cover.</summary>
public sealed record PdfRedactionResult(byte[] Pdf, int RemovedGlyphs, string RemovedText, int RemovedImages, int BlankedImages, int RemovedAnnotations, IReadOnlyList<string> Gaps)
{
    /// <summary>The <see cref="Gaps"/> in their order, each with its code, to describe them in another language
    /// (<see cref="DocumentGap.Describe"/>).</summary>
    public IReadOnlyList<DocumentGap> GapDetails { get; init; } = Gaps.Select(DocumentGap.FromText).ToList();
}

/// <summary>
/// True redaction: a new PDF in which what lies under the areas is gone from the content, not only hidden. A glyph
/// whose box meets an area is removed whole (the text after it keeps its place); an image an area covers is removed,
/// one it meets is redrawn with the pixels under the area in the fill colour; inline images an area meets and forms
/// that cannot be rewritten are removed whole; forms an area meets are rewritten; annotations whose rectangle meets
/// an area are removed; marked content around removed text loses its replacement texts. The areas are then painted.
/// The new file is written like <see cref="PdfEditor"/> writes one (document-level structures such as the outline
/// and forms are not carried over), so the original content streams are not in it. Vector graphics and shadings
/// under an area are painted over, not removed (listed in the gaps).
/// </summary>
public static class PdfRedactor
{
    private static readonly HashSet<string> PathOperators = new(StringComparer.Ordinal) { "m", "l", "c", "v", "y", "re", "sh" };

    /// <summary>Redacts the areas; the document itself is left unchanged.</summary>
    /// <exception cref="PdfRedactionException">A page that has areas (or a form drawn there under an area) shows a
    /// non-empty string with a font that cannot be resolved: no <c>Tf</c> before it, or a <c>Tf</c> naming a font absent
    /// from the resources in force. Where such glyphs lie cannot be computed, so the text could stay under an area; the
    /// redaction is refused rather than returning a document that looks redacted and is not. Pages without areas are
    /// copied as they are and never raise it.</exception>
    public static PdfRedactionResult Redact(PdfDocument document, IEnumerable<PdfRedaction> redactions, PdfRedactionOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(redactions);
        options ??= new PdfRedactionOptions();
        var byPage = redactions.GroupBy(r => r.PageNumber).ToDictionary(g => document.GetPage(g.Key).Number, g => g.Select(r => r.Area.Normalize()).ToList());
        var table = new PdfObjectTable();
        var catalog = table.Reserve();
        var tree = table.Reserve();
        var copier = new PdfObjectCopier(table);
        var numbers = (ISet<int>)document.Pages.Select(p => p.Reference?.Number ?? -1).ToHashSet();
        foreach (var page in document.Pages)
        {
            copier.Reserve(page);
        }

        var totals = new Totals();
        var pages = new List<Func<PdfReference>>();
        foreach (var page in document.Pages)
        {
            var areas = byPage.GetValueOrDefault(page.Number);
            pages.Add(areas is null && !options.RemoveMetadata
                ? () => copier.CopyPage(page, tree, numbers)
                : RedactPage(page, areas ?? [], options, table, copier, tree, numbers, totals));
        }

        // Every page has identified its replacement properties before any shared source object is copied.
        var kids = pages.Select(copy => (PdfObject)copy()).ToList();
        table.Set(tree, new PdfDictionary().SetName("Type", "Pages").Set("Kids", new PdfArray(kids)).SetNumber("Count", kids.Count));
        table.Set(catalog, new PdfDictionary().SetName("Type", "Catalog").Set("Pages", tree));
        var info = options.RemoveMetadata ? new PdfDictionary().Set("Producer", PdfString.FromText(PdfEditor.LibraryName)) : PdfEditor.Information(document.Information);
        using var output = new MemoryStream();
        table.Write(output, catalog, table.Add(info));
        return new PdfRedactionResult(output.ToArray(), totals.Glyphs, totals.Text.ToString(), totals.RemovedImages, totals.BlankedImages, totals.Annotations, totals.Gaps.Messages) { GapDetails = totals.Gaps.ToList() };
    }

    /// <summary>The areas of every occurrence of <paramref name="text"/> on the pages, compared ordinally (or ignoring
    /// case), in page order. Each line of the page layout is searched as its words joined by single spaces, so an
    /// occurrence may span words of one line but not two lines; it gives one area covering its letters.</summary>
    /// <exception cref="ArgumentException"><paramref name="text"/> is empty.</exception>
    public static IReadOnlyList<PdfRedaction> FindText(PdfDocument document, string text, bool ignoreCase = false)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentException.ThrowIfNullOrEmpty(text);
        var comparison = ignoreCase ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        return RedactionTextSearch.Find(document, line => RedactionTextSearch.Ordinal(line, text, comparison));
    }

    /// <summary>The areas of every non-empty match of <paramref name="pattern"/> on the pages, line by line as
    /// <see cref="FindText(PdfDocument, string, bool)"/> searches.</summary>
    public static IReadOnlyList<PdfRedaction> FindText(PdfDocument document, System.Text.RegularExpressions.Regex pattern)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(pattern);
        return RedactionTextSearch.Find(document, line => RedactionTextSearch.Pattern(line, pattern));
    }

    /// <summary>Redacts every occurrence of <paramref name="text"/> (<see cref="FindText(PdfDocument, string, bool)"/>):
    /// its glyphs are removed from the content, not only covered. With no occurrence, the document is still rewritten.</summary>
    /// <exception cref="ArgumentException"><paramref name="text"/> is empty.</exception>
    /// <exception cref="PdfRedactionException">See <see cref="Redact"/>.</exception>
    public static PdfRedactionResult RedactText(PdfDocument document, string text, bool ignoreCase = false, PdfRedactionOptions? options = null) =>
        Redact(document, FindText(document, text, ignoreCase), options);

    /// <summary>Redacts every match of <paramref name="pattern"/> (<see cref="FindText(PdfDocument, System.Text.RegularExpressions.Regex)"/>).</summary>
    /// <exception cref="PdfRedactionException">See <see cref="Redact"/>.</exception>
    public static PdfRedactionResult RedactText(PdfDocument document, System.Text.RegularExpressions.Regex pattern, PdfRedactionOptions? options = null) =>
        Redact(document, FindText(document, pattern), options);

    /// <exception cref="PdfRedactionException">See <see cref="Redact"/>.</exception>
    private static Func<PdfReference> RedactPage(PdfPage page, List<PdfRectangle> areas, PdfRedactionOptions options, PdfObjectTable table, PdfObjectCopier copier, PdfReference tree, ISet<int> numbers, Totals totals)
    {
        var store = page.Store;
        var pending = new List<(PdfReference Target, PdfObject Value)>();
        PdfObject Register(PdfStream stream)
        {
            var placeholder = new PdfDictionary();
            var target = table.Reserve();
            copier.Substitute(placeholder, target);
            pending.Add((target, stream));
            return placeholder;
        }

        var context = new RedactionContext(store, areas, options.Fill, Register);
        var content = page.ContentBytes();
        var rewritten = areas.Count == 0 ? null : RedactionRewriter.Rewrite(context, content, page.Resources, Matrix.Identity, 0);
        var body = rewritten?.Content ?? content;
        var entries = new PdfDictionary();
        foreach (var (key, value) in page.Dictionary.Entries.Where(e => !(options.RemoveMetadata && e.Key == "Metadata")))
        {
            entries.Set(key, value);
        }

        if (areas.Count > 0)
        {
            entries.Set("Contents", Register(RedactionContext.Compressed(Painted(body, areas, options.Fill))));
            entries.Set("Annots", Annotations(store, page, areas, totals));

            // The thumbnail is a picture of the page before redaction.
            entries.Remove("Thumb");
            if (ContentStreamReader.Read(body).Any(o => PathOperators.Contains(o.Operator)))
            {
                context.Gaps.Add(DocumentGap.Of(RedactGapCodes.RedactVectorsPaintedOver));
            }
        }

        // Delay copying until every rewritten form and mark has identified its replacement texts. A named
        // property can be shared by aliases, forms and unredacted occurrences; none may retain its old text.
        foreach (var properties in context.ReplacementProperties)
        {
            var target = table.Reserve();
            copier.Substitute(properties, target);
            pending.Add((target, RedactionRewriter.WithoutReplacementText(properties)));
        }

        totals.Add(context);
        return () =>
        {
            foreach (var (target, value) in pending)
            {
                table.Set(target, copier.CopyObject(store, value));
            }

            return copier.CopyPage(page, tree, numbers, entries: entries, resources: rewritten?.Resources ?? page.Resources);
        };
    }

    // The page's own drawing inside q/Q (whatever it leaves in the graphics state), then the areas filled.
    private static byte[] Painted(byte[] content, List<PdfRectangle> areas, PdfColor fill)
    {
        var rgb = FormattableString.Invariant($"{fill.R / 255.0:0.###} {fill.G / 255.0:0.###} {fill.B / 255.0:0.###} rg\n");
        var rectangles = string.Concat(areas.Select(a => FormattableString.Invariant($"{a.Left:0.###} {a.Bottom:0.###} {a.Width:0.###} {a.Height:0.###} re\n")));
        return [.. "q\n"u8, .. content, .. "\nQ\nq\n"u8, .. System.Text.Encoding.ASCII.GetBytes(rgb + rectangles + "f\nQ\n")];
    }

    private static PdfArray? Annotations(Reading.PdfObjectStore store, PdfPage page, List<PdfRectangle> areas, Totals totals)
    {
        if (store.Get<PdfArray>(page.Dictionary, "Annots") is not { } annotations)
        {
            return null;
        }

        var kept = new List<PdfObject>();
        foreach (var item in annotations.Items)
        {
            var rect = store.Resolve(item) is PdfDictionary annotation && store.Get<PdfArray>(annotation, "Rect") is { Count: 4 } r
                ? new PdfRectangle(Number(store, r[0]), Number(store, r[1]), Number(store, r[2]), Number(store, r[3])).Normalize()
                : (PdfRectangle?)null;
            if (rect is { } box && areas.Any(a => box.Left < a.Right && box.Right > a.Left && box.Bottom < a.Top && box.Top > a.Bottom))
            {
                totals.Annotations++;
            }
            else
            {
                kept.Add(item);
            }
        }

        return new PdfArray(kept);
    }

    private static double Number(Reading.PdfObjectStore store, PdfObject value) => store.Resolve(value) is PdfNumber n ? n.Value : 0;

    private sealed class Totals
    {
        public int Glyphs { get; private set; }

        public System.Text.StringBuilder Text { get; } = new();

        public int RemovedImages { get; private set; }

        public int BlankedImages { get; private set; }

        public int Annotations { get; set; }

        public GapSet Gaps { get; } = new();

        public void Add(RedactionContext context)
        {
            Glyphs += context.RemovedGlyphs;
            Text.Append(context.RemovedText);
            RemovedImages += context.RemovedImages;
            BlankedImages += context.BlankedImages;
            Gaps.UnionWith(context.Gaps);
        }
    }
}
