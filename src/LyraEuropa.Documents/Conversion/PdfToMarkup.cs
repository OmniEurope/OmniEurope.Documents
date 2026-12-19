// SPDX-License-Identifier: EUPL-1.2
using LyraEuropa.Documents.Internal;
using LyraEuropa.Documents.Pdf;

namespace LyraEuropa.Documents.Conversion;

/// <summary>A PDF converted into Markdown: the text, the pictures it refers to, what the conversion leaves out or
/// approximates, and the scanned pages.</summary>
/// <param name="Markdown">The Markdown text.</param>
/// <param name="Images">The pictures the Markdown refers to, as <see cref="WordToMarkdown"/> returns them.</param>
/// <param name="Gaps">What the PDF to Word step and the Markdown step left out or approximate.</param>
public sealed record PdfMarkdownResult(string Markdown, IReadOnlyList<WordMarkdownImage> Images, IReadOnlyList<string> Gaps)
{
    /// <summary>The <see cref="Gaps"/> in their order, each with its code (<see cref="DocumentGap.Describe"/>).</summary>
    public IReadOnlyList<DocumentGap> GapDetails { get; init; } = Gaps.Select(DocumentGap.FromText).ToList();

    /// <summary>The 1-based numbers of the scanned pages (<see cref="PdfWordResult.ScannedPages"/>).</summary>
    public IReadOnlyList<int> ScannedPages { get; init; } = [];

    /// <summary>The 1-based numbers of the scanned pages a recognizer read (<see cref="PdfWordResult.RecognizedPages"/>).</summary>
    public IReadOnlyList<int> RecognizedPages { get; init; } = [];
}

/// <summary>
/// PDF to Markdown, through <see cref="PdfToWord"/> and <see cref="WordToMarkdown"/>: headings, paragraphs, bold and
/// italic, tables and pictures as those two conversions give them. Text is read from the text layer only; scanned
/// pages are reported in <see cref="PdfMarkdownResult.ScannedPages"/>.
/// </summary>
public static class PdfToMarkdown
{
    /// <summary>Converts an opened PDF.</summary>
    public static PdfMarkdownResult Convert(PdfDocument document, PdfWordOptions? options = null, WordMarkdownOptions? markdownOptions = null) =>
        Convert(document, options, markdownOptions, CancellationToken.None);

    /// <summary>Converts an opened PDF, checking <paramref name="cancellationToken"/> before each page.</summary>
    /// <param name="document">The PDF.</param>
    /// <param name="options">The PDF to Word options, or null for the defaults.</param>
    /// <param name="markdownOptions">The Markdown options, or null for the defaults.</param>
    /// <param name="cancellationToken">Cancels the conversion.</param>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    public static PdfMarkdownResult Convert(PdfDocument document, PdfWordOptions? options, WordMarkdownOptions? markdownOptions, CancellationToken cancellationToken)
    {
        var word = PdfToWord.Convert(document, options, cancellationToken);
        var markdown = WordToMarkdown.Convert(word.Document, markdownOptions);
        var gaps = new GapSet(word.GapDetails);
        gaps.UnionWith(markdown.GapDetails);
        return new PdfMarkdownResult(markdown.Markdown, markdown.Images, gaps.Messages)
        {
            GapDetails = gaps.ToList(),
            ScannedPages = word.ScannedPages,
            RecognizedPages = word.RecognizedPages,
        };
    }

    /// <summary>Opens a PDF and converts it.</summary>
    /// <exception cref="InvalidDataException">The data is not a readable PDF.</exception>
    public static PdfMarkdownResult Convert(byte[] pdf, PdfWordOptions? options = null, WordMarkdownOptions? markdownOptions = null) =>
        Convert(pdf, options, markdownOptions, CancellationToken.None);

    /// <summary>Opens a PDF and converts it, checking <paramref name="cancellationToken"/> before each page.</summary>
    /// <param name="pdf">The PDF file.</param>
    /// <param name="options">The PDF to Word options, or null for the defaults.</param>
    /// <param name="markdownOptions">The Markdown options, or null for the defaults.</param>
    /// <param name="cancellationToken">Cancels the conversion.</param>
    /// <exception cref="InvalidDataException">The data is not a readable PDF.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    public static PdfMarkdownResult Convert(byte[] pdf, PdfWordOptions? options, WordMarkdownOptions? markdownOptions, CancellationToken cancellationToken) =>
        Convert(PdfDocument.Open(pdf), options, markdownOptions, cancellationToken);
}

/// <summary>A PDF converted into HTML: the page, its style sheet and pictures, what the conversion leaves out or
/// approximates, and the scanned pages.</summary>
/// <param name="Html">The HTML page.</param>
/// <param name="Gaps">What the PDF to Word step and the HTML step left out or approximate.</param>
public sealed record PdfHtmlResult(string Html, IReadOnlyList<string> Gaps)
{
    /// <summary>The style sheet of the page (<see cref="WordHtmlResult.StyleSheet"/>).</summary>
    public string StyleSheet { get; init; } = string.Empty;

    /// <summary>The pictures written apart from the page (<see cref="WordHtmlResult.Images"/>).</summary>
    public IReadOnlyList<WordHtmlImage> Images { get; init; } = [];

    /// <summary>The <see cref="Gaps"/> in their order, each with its code (<see cref="DocumentGap.Describe"/>).</summary>
    public IReadOnlyList<DocumentGap> GapDetails { get; init; } = Gaps.Select(DocumentGap.FromText).ToList();

    /// <summary>The 1-based numbers of the scanned pages (<see cref="PdfWordResult.ScannedPages"/>).</summary>
    public IReadOnlyList<int> ScannedPages { get; init; } = [];

    /// <summary>The 1-based numbers of the scanned pages a recognizer read (<see cref="PdfWordResult.RecognizedPages"/>).</summary>
    public IReadOnlyList<int> RecognizedPages { get; init; } = [];
}

/// <summary>
/// PDF to HTML, through <see cref="PdfToWord"/> and <see cref="WordToHtml"/> (the document is saved and read back,
/// so every paragraph carries its address): headings, paragraphs, bold and italic, tables and pictures as those two
/// conversions give them. Text is read from the text layer only; scanned pages are reported in
/// <see cref="PdfHtmlResult.ScannedPages"/>.
/// </summary>
public static class PdfToHtml
{
    /// <summary>Converts an opened PDF.</summary>
    public static PdfHtmlResult Convert(PdfDocument document, PdfWordOptions? options = null, WordHtmlOptions? htmlOptions = null) =>
        Convert(document, options, htmlOptions, CancellationToken.None);

    /// <summary>Converts an opened PDF, checking <paramref name="cancellationToken"/> before each page.</summary>
    /// <param name="document">The PDF.</param>
    /// <param name="options">The PDF to Word options, or null for the defaults.</param>
    /// <param name="htmlOptions">The HTML options, or null for the defaults.</param>
    /// <param name="cancellationToken">Cancels the conversion.</param>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    public static PdfHtmlResult Convert(PdfDocument document, PdfWordOptions? options, WordHtmlOptions? htmlOptions, CancellationToken cancellationToken)
    {
        var word = PdfToWord.Convert(document, options, cancellationToken);
        var html = WordToHtml.Convert(word.Document.ToArray(), htmlOptions);
        var gaps = new GapSet(word.GapDetails);
        gaps.UnionWith(html.GapDetails);
        return new PdfHtmlResult(html.Html, gaps.Messages)
        {
            StyleSheet = html.StyleSheet,
            Images = html.Images,
            GapDetails = gaps.ToList(),
            ScannedPages = word.ScannedPages,
            RecognizedPages = word.RecognizedPages,
        };
    }

    /// <summary>Opens a PDF and converts it.</summary>
    /// <exception cref="InvalidDataException">The data is not a readable PDF.</exception>
    public static PdfHtmlResult Convert(byte[] pdf, PdfWordOptions? options = null, WordHtmlOptions? htmlOptions = null) =>
        Convert(pdf, options, htmlOptions, CancellationToken.None);

    /// <summary>Opens a PDF and converts it, checking <paramref name="cancellationToken"/> before each page.</summary>
    /// <param name="pdf">The PDF file.</param>
    /// <param name="options">The PDF to Word options, or null for the defaults.</param>
    /// <param name="htmlOptions">The HTML options, or null for the defaults.</param>
    /// <param name="cancellationToken">Cancels the conversion.</param>
    /// <exception cref="InvalidDataException">The data is not a readable PDF.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    public static PdfHtmlResult Convert(byte[] pdf, PdfWordOptions? options, WordHtmlOptions? htmlOptions, CancellationToken cancellationToken) =>
        Convert(PdfDocument.Open(pdf), options, htmlOptions, cancellationToken);
}
