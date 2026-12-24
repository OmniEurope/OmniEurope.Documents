// SPDX-License-Identifier: EUPL-1.2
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
    /// except an entry or a packet that repeats removed text or cannot be read (listed in the gaps), and the producer follows the rule of
    /// <see cref="PdfInformation"/>.</summary>
    public bool RemoveMetadata { get; init; }

    /// <summary>True (the default) to write only what the pages display: the new file is made again from what drawing
    /// them takes, and everything else is left out, whether it resembles the removed text or not. The pages look the same
    /// outside the areas; notes, stamps and filled fields that are seen become drawings of the page. The reader loses the
    /// document information, bookmarks, links, form fields, electronic signatures, accessibility tags and descriptions,
    /// attached files, scripts, page labels and named destinations, layers, invisible text (that of a scan made
    /// searchable) and the descriptions held in images; each kind the document had is listed in the gaps with a code that
    /// ends in <c>Removed</c>.
    /// <para>False to keep all this and only compare it with the removed text: what repeats or resembles that text is
    /// listed in the gaps, to be checked by a person. A comparison cannot recognise every way of writing a text again:
    /// choose it only for a document whose notes, links and fields must stay, and read it before sending it.</para>
    /// <para>It applies when there is something to redact: an area, or a text asked for. Without any, the document is
    /// copied with its notes and its information.</para></summary>
    public bool KeepOnlyDisplayedContent { get; init; } = true;
}

/// <summary>What a redaction removed: glyphs (with their text, for an audit), images dropped or redrawn, annotations;
/// and what it could only cover, had to keep or could not check. What a page draws many times the same way at the same
/// place is counted once.</summary>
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
/// area loses its replacement texts. The areas are then painted. Text written from top to bottom is placed as such.
/// By default the new file holds only what the pages display (<see cref="PdfRedactionOptions.KeepOnlyDisplayedContent"/>);
/// otherwise it is written like <see cref="PdfEditor"/> writes one (document-level structures such as the outline,
/// the structure tree and forms are not carried over), and what it keeps is compared with the removed text. Either way
/// nothing in it leads to what was removed: a drawing that a page only names, without drawing it, leaves too.
/// What left with the rest, what stays and what could not be checked are listed in the gaps, with the numbers of the pages.
/// </summary>
/// <remarks>
/// <para>Reported in both modes: content that is also drawn outside the areas; lines and shapes under an area, and the
/// gradients of a page that has one, which are painted over and not removed; letters whose font does not say what they are, or
/// whose font the document does not give; and whatever could not be read, searched or placed.</para>
/// <para>When areas are redacted, also reported in both modes: removed words that a page still shows, when they have four letters
/// or more, a capital or both letters and digits, and are not very common; removed lines of eight characters or more; and removed numbers,
/// whatever separates their digits (a colon aside) and with or without their decimals: of five digits or more, of eight or more when spaces
/// cut them (of five when three digits follow each space), by their last eight digits when they have more, or of four digits when they
/// stand alone and are not a year from 1900 to 2099.
/// Not reported, because they are on most pages: numbers of one to three digits, years, and numbers of four digits beside others.
/// Not reported either, of what was removed: a number of less than eight digits cut by spaces and without decimals, that starts with 0 or
/// follows a plus sign and has another number after it, taken for the start of a telephone (02 555 of 02 555 12 34, but also 012 345 of
/// 012 345 12 and 12 500 of +12 500 3); and a price of three digits and decimals after a space and one to three digits that do not start
/// with 0, taken for the end of an amount (500,00 of 1 500,00, but also 848,53 of 2 848,53).
/// Not reported either: a date with its digits in another order, and other words that a page still shows, those of three letters or less,
/// in lower case, inside a longer word, spelled otherwise or drawn in several pieces
/// (<see cref="RedactText(PdfDocument, string, bool, PdfRedactionOptions)"/> looks for a given text).</para>
/// <para>When only displayed content is kept, not reported: words inside images or drawn as outlines; text a page draws where or as
/// nobody sees it (outside its edges or a clipping path, behind something else, in the colour of the paper, at a tiny size, as a
/// clipping path only, with an empty glyph), except invisible, fully transparent or size 0 text, which is removed; bytes hidden after the pixels of a
/// fax (CCITT) image or the points of a mesh, in the compressed data of an image, or in the glyph names, unused bytes and program text of a font.</para>
/// <para>When everything is kept, also reported: removed text that notes, links, fields, scripts, hidden descriptions or
/// comments repeat, whatever the case, percent, script and character escapes decoded; what only resembles it (a word inside a longer
/// one, from five letters, or four with a capital or a digit; a word of two or three letters that is a line of its own or has a
/// capital, a number of three digits; a word without its accents; the last eight digits of a longer number; letters written
/// from the end); embedded files and signatures. Not reported: words inside images or drawn as outlines; names in the syntax of the file (resources, glyphs, tags, fonts); text inside
/// fonts, colour profiles, functions, character maps, image data, and after the end of compressed data; text encoded otherwise than above (Base64, hexadecimal,
/// encryption); the name of the author of a removed note as the author of other notes; and, of the short words of a removed line,
/// those with neither a capital nor a digit, the very common ones and the numbers of one or two digits.</para>
/// <para>Not removed and not reported: the room a removed text took stays as wide as it was; and an embedded font keeps the
/// shapes of the letters it had, except, when only displayed content is kept, those of compact (CFF) and composite TrueType fonts
/// that no page uses any more. Even then a font keeps every shape when the file does not tell for certain which one each letter still
/// shown has: a simple TrueType font, a font read through a predefined character map other than Identity-H and Identity-V or through a map that
/// leaves a doubt, a compact font whose names or encoding do not lead to one shape for each code.</para>
/// </remarks>
public static class PdfRedactor
{
    /// <summary>Redacts the areas; the document itself is left unchanged.</summary>
    /// <exception cref="PdfRedactionException">A page that has areas (or a form drawn there under an area) shows a
    /// non-empty string with a font that cannot be resolved: no <c>Tf</c> before it, or a <c>Tf</c> naming a font absent
    /// from the resources in force. Where such glyphs lie cannot be computed, so the text could stay under an area; the
    /// redaction is refused rather than returning a document that looks redacted and is not. So is it when an inline image kept
    /// there holds the letters that end it (<c>EI</c>) in its data: viewers may not agree on what follows. Pages without areas are
    /// copied as they are and never raise it.</exception>
    public static PdfRedactionResult Redact(PdfDocument document, IEnumerable<PdfRedaction> redactions, PdfRedactionOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(redactions);
        return Redact(document, new RedactionFindings(redactions.ToList(), [], document.Pages.Where(p => p.IsReadInPart).Select(p => p.Number).ToList()), options, null);
    }

    private static PdfRedactionResult RedactText(PdfDocument document, RedactionTarget target, PdfRedactionOptions? options)
    {
        return Redact(document, RedactionTextSearch.Find(document, target), options, target);
    }

    private static PdfRedactionResult Redact(PdfDocument document, RedactionFindings found, PdfRedactionOptions? options, RedactionTarget? target)
    {
        options ??= new PdfRedactionOptions();
        var byPage = found.Areas.GroupBy(r => r.PageNumber).ToDictionary(g => document.GetPage(g.Key).Number, g => g.Select(r => r.Area.Normalize()).ToList());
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
        foreach (var page in found.SplitPages)
        {
            context.Gaps.Add(RedactGapCodes.RedactTextRemainsElsewhere, page);
        }

        foreach (var page in found.PartPages)
        {
            context.Gaps.Add(RedactGapCodes.RedactUncheckedContent, page);
        }

        var plan = redacts ? new RedactionPlan(document, byPage, context) : null;

        // Everything that leaves is known before anything is copied, whichever page or object leads to it first.
        plan?.Prepare(copier, target is not null, !options.KeepOnlyDisplayedContent);
        if (plan is not null && options.KeepOnlyDisplayedContent)
        {
            var pages = new DisplayedDocument(document, plan, context, table).Write(tree);
            return Finish(table, catalog, tree, pages, Anonymous(), context, plan);
        }

        var numbers = (ISet<int>)document.Pages.Select(p => p.Reference?.Number ?? -1).ToHashSet();
        var kids = document.Pages.Select(page => (PdfObject)copier.CopyPage(page, tree, numbers, entries: plan?[page].Entries, resources: plan?[page].Resources)).ToList();
        var residue = new RedactionResidue(document.Store, table, context, plan?.PagesOf(copier) ?? []);
        if (redacts)
        {
            residue.Scan(kids.Cast<PdfReference>().ToList());
        }

        var information = redacts && !options.RemoveMetadata ? residue.Clean(document.Information) : document.Information;
        return Finish(table, catalog, tree, kids, options.RemoveMetadata ? Anonymous() : PdfEditor.Information(information), context, plan);
    }

    private static PdfDictionary Anonymous() => new PdfDictionary().Set("Producer", PdfString.FromText(PdfEditor.LibraryName));

    private static PdfRedactionResult Finish(PdfObjectTable table, PdfReference catalog, PdfReference tree, IReadOnlyList<PdfObject> pages, PdfDictionary info, RedactionContext context, RedactionPlan? plan)
    {
        table.Set(tree, new PdfDictionary().SetName("Type", "Pages").Set("Kids", new PdfArray(pages)).SetNumber("Count", pages.Count));
        table.Set(catalog, new PdfDictionary().SetName("Type", "Catalog").Set("Pages", tree));
        using var output = new MemoryStream();
        table.Write(output, catalog, table.Add(info));
        var gaps = context.Gaps.ToGapSet();
        return new PdfRedactionResult(output.ToArray(), context.RemovedGlyphs, context.RemovedText.ToString(), context.RemovedImages, context.BlankedImages, plan?.RemovedAnnotations ?? 0, gaps.Messages) { GapDetails = gaps.ToList() };
    }

    // Entries that lead beside what the pages show, to the same content in another form: the private data of the
    // applications, the parts and the structure of the document, which are not carried over.
    private static bool IsBeside(PdfDictionary dictionary, string key) =>
        key is "PieceInfo" or "DPart" || (key == "SD" && (dictionary.ContainsKey("S") || dictionary.ContainsKey("D")));

    /// <summary>The areas of every occurrence of <paramref name="text"/> on the pages, compared ordinally (or ignoring
    /// case), in page order. Each line of the page layout is searched as its words joined by single spaces, so an
    /// occurrence may span words of one line but not two lines; it gives one area over its letters. Ligatures, decomposed
    /// accents and the different spaces are compared as the characters they stand for. Redact the areas with the same
    /// <paramref name="document"/>: a page too large to be read whole is then listed in the gaps.</summary>
    /// <exception cref="ArgumentException"><paramref name="text"/> is empty.</exception>
    public static IReadOnlyList<PdfRedaction> FindText(PdfDocument document, string text, bool ignoreCase = false)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentException.ThrowIfNullOrEmpty(text);
        return RedactionTextSearch.Find(document, RedactionTarget.Of(text, ignoreCase)).Areas;
    }

    /// <summary>The areas of every non-empty match of <paramref name="pattern"/> on the pages, line by line as
    /// <see cref="FindText(PdfDocument, string, bool)"/> searches.</summary>
    public static IReadOnlyList<PdfRedaction> FindText(PdfDocument document, System.Text.RegularExpressions.Regex pattern)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(pattern);
        return RedactionTextSearch.Find(document, RedactionTarget.Of(pattern)).Areas;
    }

    /// <summary>Redacts every occurrence of <paramref name="text"/> (<see cref="FindText(PdfDocument, string, bool)"/>):
    /// its glyphs are removed from the content, not only covered. With no occurrence, the document is still rewritten.
    /// Where the text is not drawn on a page line it is not redacted: it is dropped from the information and metadata of the
    /// document, and listed in the gaps when it runs over two lines of a paragraph, has its letters drawn far apart, or
    /// stands in a note, a link, a field, a script or a hidden description that the new file keeps. A text that differs by its accents, or
    /// by its case with <paramref name="ignoreCase"/> false, is not redacted either and is listed as resembling. Letters
    /// whose font does not say what they are are listed too.</summary>
    /// <exception cref="ArgumentException"><paramref name="text"/> is empty.</exception>
    /// <exception cref="PdfRedactionException">See <see cref="Redact(PdfDocument, IEnumerable{PdfRedaction}, PdfRedactionOptions)"/>.</exception>
    public static PdfRedactionResult RedactText(PdfDocument document, string text, bool ignoreCase = false, PdfRedactionOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentException.ThrowIfNullOrEmpty(text);
        return RedactText(document, RedactionTarget.Of(text, ignoreCase), options);
    }

    /// <summary>Redacts every match of <paramref name="pattern"/> (<see cref="FindText(PdfDocument, System.Text.RegularExpressions.Regex)"/>).
    /// A match that runs over two lines of a paragraph, joined by a space or at a hyphen, is listed in the gaps; one whose
    /// letters are drawn far apart is found only as the spaced words it makes. Give the pattern a time limit: a text on
    /// which it takes longer outside the page lines is listed as not checked.</summary>
    /// <exception cref="PdfRedactionException">See <see cref="Redact(PdfDocument, IEnumerable{PdfRedaction}, PdfRedactionOptions)"/>.</exception>
    public static PdfRedactionResult RedactText(PdfDocument document, System.Text.RegularExpressions.Regex pattern, PdfRedactionOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(pattern);
        return RedactText(document, RedactionTarget.Of(pattern), options);
    }
}
