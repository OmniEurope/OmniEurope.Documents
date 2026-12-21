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
    /// producer being metadata too) and the XMP metadata of the pages and of what they draw. Otherwise they are kept,
    /// except an entry or a packet that carries removed text (listed in the gaps), and the producer follows the rule of
    /// <see cref="PdfInformation"/>.</summary>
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
/// an area are removed, with their pop-up windows and the replies to them; marked content around what lies under an
/// area loses its replacement texts. The areas are then painted.
/// The new file is written like <see cref="PdfEditor"/> writes one (document-level structures such as the outline,
/// the structure tree and forms are not carried over), and nothing in it leads to what was removed: a drawing that
/// a page only names, without drawing it, leaves too. What stays is listed in the gaps: content that is also drawn
/// outside the areas, removed text that notes, links or fields repeat there, embedded files, and vector graphics
/// and shadings under an area, which are painted over and not removed.
/// </summary>
/// <remarks>Two hints are not removed and not reported: an embedded font keeps the shapes of the letters it had, and
/// the room a removed text took stays as wide as it was.</remarks>
public static class PdfRedactor
{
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
        return Redact(document, redactions, options, null);
    }

    private static PdfRedactionResult Redact(PdfDocument document, IEnumerable<PdfRedaction> redactions, PdfRedactionOptions? options, Func<string, bool>? target)
    {
        options ??= new PdfRedactionOptions();
        var byPage = redactions.GroupBy(r => r.PageNumber).ToDictionary(g => document.GetPage(g.Key).Number, g => g.Select(r => r.Area.Normalize()).ToList());
        var redacts = byPage.Count > 0 || target is not null;
        var table = new PdfObjectTable();
        var catalog = table.Reserve();
        var tree = table.Reserve();
        var copier = new PdfObjectCopier(table) { LeaveOut = (dictionary, key) => (options.RemoveMetadata && key == "Metadata") || (redacts && IsBeside(dictionary, key)) };
        foreach (var page in document.Pages)
        {
            copier.Reserve(page);
        }

        var context = new RedactionContext(document.Store, options.Fill, copier, new RemovedText(target));
        var plan = redacts ? new RedactionPlan(document, byPage, context) : null;

        // Everything that leaves is known before anything is copied, whichever page or object leads to it first.
        plan?.Prepare(copier, target is not null);
        var numbers = (ISet<int>)document.Pages.Select(p => p.Reference?.Number ?? -1).ToHashSet();
        var kids = document.Pages.Select(page => (PdfObject)copier.CopyPage(page, tree, numbers, entries: plan?[page].Entries, resources: plan?[page].Resources)).ToList();
        table.Set(tree, new PdfDictionary().SetName("Type", "Pages").Set("Kids", new PdfArray(kids)).SetNumber("Count", kids.Count));
        table.Set(catalog, new PdfDictionary().SetName("Type", "Catalog").Set("Pages", tree));
        var residue = new RedactionResidue(document.Store, table, context.Removed, context.Gaps);
        if (redacts)
        {
            residue.Scan();
        }

        var information = redacts && !options.RemoveMetadata ? residue.Clean(document.Information) : document.Information;
        var info = options.RemoveMetadata ? new PdfDictionary().Set("Producer", PdfString.FromText(PdfEditor.LibraryName)) : PdfEditor.Information(information);
        using var output = new MemoryStream();
        table.Write(output, catalog, table.Add(info));
        return new PdfRedactionResult(output.ToArray(), context.RemovedGlyphs, context.RemovedText.ToString(), context.RemovedImages, context.BlankedImages, plan?.RemovedAnnotations ?? 0, context.Gaps.Messages) { GapDetails = context.Gaps.ToList() };
    }

    // Entries that lead beside what the pages show, to the same content in another form: the private data of the
    // applications, the parts and the structure of the document, which are not carried over.
    private static bool IsBeside(PdfDictionary dictionary, string key) =>
        key is "PieceInfo" or "DPart" || (key == "SD" && (dictionary.ContainsKey("S") || dictionary.ContainsKey("D")));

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
    /// its glyphs are removed from the content, not only covered. With no occurrence, the document is still rewritten.
    /// Where the text is not drawn on a page line (information, notes, links, over two lines...) it is dropped or listed in the gaps.</summary>
    /// <exception cref="ArgumentException"><paramref name="text"/> is empty.</exception>
    /// <exception cref="PdfRedactionException">See <see cref="Redact(PdfDocument, IEnumerable{PdfRedaction}, PdfRedactionOptions)"/>.</exception>
    public static PdfRedactionResult RedactText(PdfDocument document, string text, bool ignoreCase = false, PdfRedactionOptions? options = null) =>
        Redact(document, FindText(document, text, ignoreCase), options, Contains(text, ignoreCase ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal));

    /// <summary>Redacts every match of <paramref name="pattern"/> (<see cref="FindText(PdfDocument, System.Text.RegularExpressions.Regex)"/>).</summary>
    /// <exception cref="PdfRedactionException">See <see cref="Redact(PdfDocument, IEnumerable{PdfRedaction}, PdfRedactionOptions)"/>.</exception>
    public static PdfRedactionResult RedactText(PdfDocument document, System.Text.RegularExpressions.Regex pattern, PdfRedactionOptions? options = null) =>
        Redact(document, FindText(document, pattern), options, value => pattern.Matches(value).Any(m => m.Length > 0));

    // The text as it is, or, unless it is short, whatever the spaces and line ends inside it.
    private static Func<string, bool> Contains(string text, StringComparison comparison)
    {
        var joined = RemovedText.WithoutSpaces(text);
        return value => value.Contains(text, comparison) || (joined.Length > 3 && RemovedText.WithoutSpaces(value).Contains(joined, comparison));
    }
}
