// SPDX-License-Identifier: EUPL-1.2
using OmniEurope.Documents.Conversion.WordLayout;
using OmniEurope.Documents.Fonts;
using OmniEurope.Documents.Internal;
using OmniEurope.Documents.Pdf;
using OmniEurope.Documents.Pdf.Writing;
using OmniEurope.Documents.Word;

namespace OmniEurope.Documents.Conversion;

/// <summary>Options of <see cref="WordToPdf"/>.</summary>
public sealed record WordPdfOptions
{
    /// <summary>Fonts to draw with; the bundled fonts by default (Arial, Calibri, Times New Roman... map to
    /// metric-compatible faces). Register the document's own fonts here for an exact rendering.</summary>
    public FontLibrary? Fonts { get; init; }

    /// <summary>Adds an outline entry for each heading (paragraph with an outline level).</summary>
    public bool Bookmarks { get; init; } = true;

    /// <summary>PDF/A-2b or PDF/A-2u output (<see cref="PdfDocumentBuilder.Conformance"/>); a plain PDF by default.</summary>
    public PdfConformance Conformance { get; init; }

    /// <summary>The document information written to the PDF (Info dictionary, and XMP under PDF/A). Each entry left
    /// null takes the document's own core property (title, author, subject, keywords); an empty string leaves the
    /// entry out. The creator defaults to <c>OmniEurope.Documents</c>; a producer given here is written as given,
    /// otherwise <c>OmniEurope.Documents</c>; dates are written only when given here. Null: the document's own.</summary>
    public PdfInformation? Information { get; init; }
}

/// <summary>A converted document: the PDF, its page count and what the conversion could not render faithfully.</summary>
public sealed record WordPdfResult(byte[] Pdf, int PageCount, IReadOnlyList<string> Gaps)
{
    /// <summary>Each font family the document asks for, in order of first use, with the font that drew it and
    /// whether it is the requested one (Calibri drawn with Carlito, Segoe UI with Selawik...).</summary>
    public IReadOnlyList<FontUse> Fonts { get; init; } = [];

    /// <summary>The <see cref="Gaps"/> in their order, each with its code, to describe them in another language
    /// (<see cref="DocumentGap.Describe"/>).</summary>
    public IReadOnlyList<DocumentGap> GapDetails { get; init; } = Gaps.Select(DocumentGap.FromText).ToList();
}

/// <summary>
/// Lays a Word document out into pages and writes it as PDF: styles and numbering resolved, lines broken
/// and justified, tabs, pagination with keep rules and widow control, sections and columns, tables,
/// headers and footers with page fields, footnotes and endnotes, pictures (EMF included) and text boxes.
/// Text flows around floating shapes, right-to-left paragraphs and mixed text follow the Unicode Bidirectional
/// Algorithm, columns may have unequal widths. What it renders approximately (substituted fonts, Arabic without joining
/// forms...) is listed
/// in <see cref="WordPdfResult.Gaps"/>.
/// </summary>
public static class WordToPdf
{
    private const int MaxPasses = 4;

    /// <summary>Converts a loaded document.</summary>
    public static WordPdfResult Convert(WordDocument document, WordPdfOptions? options = null) => Convert(document, options, CancellationToken.None);

    /// <summary>Converts a loaded document, checking <paramref name="cancellationToken"/> for each block laid out and
    /// each page placed and painted. A cancelled conversion returns nothing.</summary>
    /// <param name="document">The document to convert.</param>
    /// <param name="options">The conversion options, or null for the defaults.</param>
    /// <param name="cancellationToken">Cancels the conversion.</param>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    public static WordPdfResult Convert(WordDocument document, WordPdfOptions? options, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(document);
        cancellationToken.ThrowIfCancellationRequested();
        options ??= new WordPdfOptions();
        var information = document.Information;
        var builder = new PdfDocumentBuilder { Fonts = options.Fonts ?? FontLibrary.Default, Conformance = options.Conformance };
        ConversionInformation.Apply(builder, options.Information, new PdfInformation
        {
            Title = information.Title,
            Author = information.Author,
            Subject = information.Subject,
            Keywords = information.Keywords,
        });
        var context = new LayoutContext(document, builder) { CancellationToken = cancellationToken };
        var pages = Paginate(context);
        ReportFloatingShapes(document, context);
        new PagePainter(context, options.Bookmarks).Paint(pages);
        if (builder.OmittedCharacters > 0)
        {
            context.Gaps.Add(DocumentGap.Of(WordPdfGapCodes.PdfGlyphlessCharactersOmitted));
        }

        var gaps = new GapSet(document.GapDetails);
        gaps.UnionWith(context.Gaps);
        return new WordPdfResult(builder.ToArray(), pages.Count, gaps.Messages) { Fonts = context.FontUses.ToList(), GapDetails = gaps.ToList() };
    }

    // Footnotes restarting at each page are numbered after the pages of the previous layout, until the
    // numbers no longer move a footnote to another page.
    internal static List<PageFrame> Paginate(LayoutContext context)
    {
        var pages = new Paginator(context, new BlockLayout(context)).Run();
        for (var pass = 1; context.Restart(pages.ConvertAll(page => page.Footnotes.Select(note => note.Id))); pass++)
        {
            if (pass == MaxPasses)
            {
                context.Gaps.Add(DocumentGap.Of(WordPdfGapCodes.PdfFootnoteRestartUnsettled));
                break;
            }

            pages = new Paginator(context, new BlockLayout(context)).Run();
        }

        return pages;
    }

    /// <summary>Loads a .docx package and converts it.</summary>
    public static WordPdfResult Convert(byte[] docx, WordPdfOptions? options = null) => Convert(docx, options, CancellationToken.None);

    /// <summary>Loads a .docx package and converts it, checking <paramref name="cancellationToken"/> as
    /// <see cref="Convert(WordDocument, WordPdfOptions, CancellationToken)"/> does. A cancelled conversion returns nothing.</summary>
    /// <param name="docx">The .docx package.</param>
    /// <param name="options">The conversion options, or null for the defaults.</param>
    /// <param name="cancellationToken">Cancels the conversion.</param>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    public static WordPdfResult Convert(byte[] docx, WordPdfOptions? options, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Convert(WordDocument.Load(docx), options, cancellationToken);
    }

    // What the layout of floating shapes, right-to-left text and columns leaves approximate.
    private static void ReportFloatingShapes(WordDocument document, LayoutContext context)
    {
        var paragraphs = document.Blocks.OfType<WordParagraph>().ToList();
        var wrapping = paragraphs.SelectMany(p => p.Inlines).OfType<WordShape>().Where(s => s.Floating is { Wrap: not WordWrap.None }).ToList();
        if (wrapping.Exists(s => s.Floating!.Wrap is WordWrap.Tight or WordWrap.Through))
        {
            context.Gaps.Add(DocumentGap.Of(WordPdfGapCodes.PdfTightWrapByBoundingBox));
        }

        var elsewhere = document.Blocks.OfType<WordTable>().SelectMany(Shapes)
            .Concat(document.Sections.SelectMany(s => s.Headers.Values.Concat(s.Footers.Values)).SelectMany(h => h.Blocks.OfType<WordParagraph>()).SelectMany(p => p.Inlines).OfType<WordShape>());
        if (elsewhere.Any(s => s.Floating is { Wrap: not WordWrap.None }))
        {
            context.Gaps.Add(DocumentGap.Of(WordPdfGapCodes.PdfNoWrapOutsideBody));
        }

        if (paragraphs.Exists(p => p.Text.Any(c => c is >= '؀' and <= 'ۿ' or >= 'ݐ' and <= 'ࣿ')))
        {
            context.Gaps.Add(DocumentGap.Of(WordPdfGapCodes.PdfArabicWithoutJoining));
        }
    }

    private static IEnumerable<WordShape> Shapes(WordTable table) =>
        table.Rows.SelectMany(r => r.Cells).SelectMany(c => c.Blocks).SelectMany(b => b switch
        {
            WordParagraph paragraph => paragraph.Inlines.OfType<WordShape>(),
            WordTable inner => Shapes(inner),
            _ => [],
        });
}
