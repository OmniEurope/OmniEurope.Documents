// SPDX-License-Identifier: EUPL-1.2
using OmniEurope.Documents.Conversion.PdfImport;
using OmniEurope.Documents.Pdf;
using OmniEurope.Documents.Word;

namespace OmniEurope.Documents.Conversion;

/// <summary>A line of text a recognizer read on the image of a scanned page.</summary>
/// <param name="Text">The text of the line.</param>
/// <param name="BoundingBox">Where the line stands on the page, in the page's user space (points, origin at the
/// bottom left, as <see cref="PdfPage.CropBox"/>).</param>
public sealed record PdfRecognizedLine(string Text, PdfRectangle BoundingBox);

/// <summary>Options of <see cref="PdfToWord"/>.</summary>
public sealed record PdfWordOptions
{
    /// <summary>Keeps the running headers, footers and page numbers repeated across the pages (left out by
    /// default).</summary>
    public bool KeepDecorations { get; init; }

    /// <summary>Starts every page of the PDF on a new page of the document (on by default).</summary>
    public bool PageBreaks { get; init; } = true;

    /// <summary>Rebuilds tables from text laid out in aligned columns over several rows (on by default).</summary>
    public bool DetectTables { get; init; } = true;

    /// <summary>
    /// Reads the text of a scanned page (a page without a text layer): called only for such pages, its lines become
    /// paragraphs in place of the page image. The package recognizes no text itself; when null, a scanned page is
    /// kept as a picture and reported in <see cref="PdfWordResult.ScannedPages"/>.
    /// </summary>
    public Func<PdfPage, CancellationToken, IReadOnlyList<PdfRecognizedLine>>? TextRecognizer { get; init; }
}

/// <summary>A PDF converted into a Word document, with what the conversion left out or only approximates.</summary>
/// <param name="Document">The document, ready to save as .docx (<see cref="WordDocument.ToArray"/>).</param>
/// <param name="Gaps">What the conversion left out or approximates, as also listed in the document's gaps.</param>
public sealed record PdfWordResult(WordDocument Document, IReadOnlyList<string> Gaps)
{
    /// <summary>The <see cref="Gaps"/> in their order, each with its code, to describe them in another language
    /// (<see cref="DocumentGap.Describe"/>).</summary>
    public IReadOnlyList<DocumentGap> GapDetails { get; init; } = Gaps.Select(DocumentGap.FromText).ToList();

    /// <summary>The 1-based numbers of the pages without a text layer (scanned), whether a recognizer read them or
    /// not.</summary>
    public IReadOnlyList<int> ScannedPages { get; init; } = [];

    /// <summary>The 1-based numbers of the scanned pages whose text <see cref="PdfWordOptions.TextRecognizer"/>
    /// read.</summary>
    public IReadOnlyList<int> RecognizedPages { get; init; } = [];
}

/// <summary>
/// Converts a PDF into a Word document from its text layer, without recognizing any text in images. The layout
/// analysis gives the blocks of each page in reading order; a block becomes a paragraph (its lines joined, a word
/// hyphenated at a line end joined again when the next line goes on in lower case), a block printed clearly larger
/// than the body text becomes a heading (levels by size, the largest first), and a short bold line of body size a
/// heading below them; bold and italic come from the fonts of the letters, a size other than the body's is kept.
/// Text set in aligned columns over at least two rows becomes a table. Pictures are placed at their reading position
/// with their size (scaled down to the page width). Every page starts a new page. Running headers, footers and page
/// numbers repeated across pages are left out unless <see cref="PdfWordOptions.KeepDecorations"/> is set.
/// A scanned page (no text layer, an image over most of it) is kept as a picture and reported, unless
/// <see cref="PdfWordOptions.TextRecognizer"/> reads it. Left out: colours, fonts, alignment, indents, lists (their
/// markers stay as text), ruled table borders, merged cells, links, form fields, annotations and vector drawings.
/// </summary>
public static class PdfToWord
{
    /// <summary>Converts an opened PDF.</summary>
    public static PdfWordResult Convert(PdfDocument document, PdfWordOptions? options = null) => Convert(document, options, CancellationToken.None);

    /// <summary>Converts an opened PDF, checking <paramref name="cancellationToken"/> before each page.</summary>
    /// <param name="document">The PDF.</param>
    /// <param name="options">The options, or null for the defaults.</param>
    /// <param name="cancellationToken">Cancels the conversion.</param>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    public static PdfWordResult Convert(PdfDocument document, PdfWordOptions? options, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(document);
        cancellationToken.ThrowIfCancellationRequested();
        return new PdfWordWriter(options ?? new PdfWordOptions(), cancellationToken).Write(document);
    }

    /// <summary>Opens a PDF and converts it.</summary>
    /// <exception cref="InvalidDataException">The data is not a readable PDF.</exception>
    public static PdfWordResult Convert(byte[] pdf, PdfWordOptions? options = null) => Convert(pdf, options, CancellationToken.None);

    /// <summary>Opens a PDF and converts it, checking <paramref name="cancellationToken"/> before each page.</summary>
    /// <param name="pdf">The PDF file.</param>
    /// <param name="options">The options, or null for the defaults.</param>
    /// <param name="cancellationToken">Cancels the conversion.</param>
    /// <exception cref="InvalidDataException">The data is not a readable PDF.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    public static PdfWordResult Convert(byte[] pdf, PdfWordOptions? options, CancellationToken cancellationToken) =>
        Convert(PdfDocument.Open(pdf), options, cancellationToken);
}
