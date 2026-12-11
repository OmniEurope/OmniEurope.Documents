// SPDX-License-Identifier: EUPL-1.2
using System.Globalization;
using OmniEurope.Documents.Excel;
using OmniEurope.Documents.Pdf;
using OmniEurope.Documents.Word;

namespace OmniEurope.Documents.Conversion;

/// <summary>Options of <see cref="ExcelToPdf"/>.</summary>
public sealed record ExcelPdfOptions
{
    /// <summary>Culture used to display numbers and dates (invariant by default).</summary>
    public CultureInfo Culture { get; init; } = CultureInfo.InvariantCulture;

    /// <summary>Each sheet starts with its name as a heading.</summary>
    public bool SheetTitles { get; init; } = true;

    /// <summary>Light grid lines between cells, as on screen.</summary>
    public bool Gridlines { get; init; } = true;

    /// <summary>Most cells the printed ranges of all sheets may hold together, empty cells included (each sheet
    /// prints the rows times the columns of its used range). A larger workbook, such as a sheet with values in
    /// <c>A1</c> and <c>XFD1048576</c> only, throws <see cref="DocumentFormatException"/> instead of exhausting
    /// memory (a printed cell holds about 4 KB while the PDF is laid out). Default 250,000.</summary>
    public long MaxCells { get; init; } = 250_000;

    /// <summary>Options of the PDF rendering.</summary>
    public WordPdfOptions? Pdf { get; init; }

    /// <summary>The document information written to the PDF, as <see cref="WordPdfOptions.Information"/> writes it
    /// (and in its place when both are set); an entry left null takes the workbook's own title or author.</summary>
    public PdfInformation? Information { get; init; }
}

/// <summary>
/// A workbook to PDF: each sheet's used range becomes a table in its own section (landscape when it is wider
/// than a portrait page), with the displayed values, fonts, colours, fills, alignment, borders, merged cells
/// and column widths of the sheet, and its charts drawn over the cells they are anchored to (the printed range grows
/// to hold them; rows count at Excel's default height of 15 points for their placement). Frozen rows repeat at the top of each page. A number too wide for its
/// column is shortened or filled with '#', and text that does not wrap stays on one line, running on into
/// empty neighbouring cells (a fill or a border does not stop it) and is clipped at the first one holding a
/// value; text that would pass the edge of the printed range wraps in its cell instead, so nothing is lost.
/// </summary>
public static class ExcelToPdf
{
    /// <summary>Converts a loaded workbook.</summary>
    public static WordPdfResult Convert(XlsxWorkbook workbook, ExcelPdfOptions? options = null) => Convert(workbook, options, CancellationToken.None);

    /// <summary>Converts a loaded workbook, checking <paramref name="cancellationToken"/> for each worksheet read, then as
    /// <see cref="WordToPdf.Convert(WordDocument, WordPdfOptions, CancellationToken)"/> does. A cancelled conversion returns nothing.</summary>
    /// <param name="workbook">The workbook to convert.</param>
    /// <param name="options">The conversion options, or null for the defaults.</param>
    /// <param name="cancellationToken">Cancels the conversion.</param>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    public static WordPdfResult Convert(XlsxWorkbook workbook, ExcelPdfOptions? options, CancellationToken cancellationToken) =>
        WordToPdf.Convert(ToWord(workbook, options, cancellationToken), PdfOptions(options), cancellationToken);

    // The information of the Excel options wins over that of their PDF options.
    private static WordPdfOptions? PdfOptions(ExcelPdfOptions? options) =>
        options?.Information is { } information ? (options.Pdf ?? new WordPdfOptions()) with { Information = information } : options?.Pdf;

    /// <summary>Loads an .xlsx package and converts it.</summary>
    public static WordPdfResult Convert(byte[] xlsx, ExcelPdfOptions? options = null) => Convert(xlsx, options, CancellationToken.None);

    /// <summary>Loads an .xlsx package and converts it, checking <paramref name="cancellationToken"/> as
    /// <see cref="Convert(XlsxWorkbook, ExcelPdfOptions, CancellationToken)"/> does. A cancelled conversion returns nothing.</summary>
    /// <param name="xlsx">The .xlsx package.</param>
    /// <param name="options">The conversion options, or null for the defaults.</param>
    /// <param name="cancellationToken">Cancels the conversion.</param>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    public static WordPdfResult Convert(byte[] xlsx, ExcelPdfOptions? options, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Convert(XlsxWorkbook.Load(xlsx), options, cancellationToken);
    }

    /// <summary>The Word document the PDF is laid out from.</summary>
    public static WordDocument ToWord(XlsxWorkbook workbook, ExcelPdfOptions? options = null) => ToWord(workbook, options, CancellationToken.None);

    /// <summary>The Word document the PDF is laid out from, checking <paramref name="cancellationToken"/> for each worksheet.</summary>
    /// <param name="workbook">The workbook to convert.</param>
    /// <param name="options">The conversion options, or null for the defaults.</param>
    /// <param name="cancellationToken">Cancels the conversion.</param>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    public static WordDocument ToWord(XlsxWorkbook workbook, ExcelPdfOptions? options, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(workbook);
        cancellationToken.ThrowIfCancellationRequested();
        options ??= new ExcelPdfOptions();
        var ranges = workbook.Worksheets.Select(PrintedRange).ToList();
        var cells = ranges.Sum(r => r is { } used ? (long)(used.LastRow - used.FirstRow + 1) * (used.LastColumn - used.FirstColumn + 1) : 0);
        if (cells > options.MaxCells)
        {
            throw new DocumentFormatException(string.Create(CultureInfo.InvariantCulture, $"The printed ranges hold {cells:N0} cells, more than the {options.MaxCells:N0} allowed by {nameof(ExcelPdfOptions.MaxCells)}."));
        }

        var document = new WordDocument { Information = new WordInformation { Title = workbook.Title, Author = workbook.Author } };
        foreach (var gap in workbook.GapDetails.Distinct())
        {
            document.AddGap(gap);
        }

        document.Styles.DefaultParagraphProperties = new WordParagraphProperties { SpacingAfter = 0, LineSpacing = 1, LineSpacingRule = WordLineSpacingRule.Multiple };
        for (var i = 0; i < workbook.Worksheets.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var sheet = workbook.Worksheets[i];
            var table = ranges[i] is { } range ? new ExcelSheetTable(sheet, range, options).Build() : null;
            var page = ExcelSheetTable.Page(table?.Columns.Sum() ?? 0);
            if (i == 0)
            {
                document.Sections[0].Page = page;
            }
            else
            {
                document.AddSection(page);
            }

            if (options.SheetTitles)
            {
                document.AddParagraph(sheet.Name, "Heading2");
            }

            if (table is not null)
            {
                document.AddTable(table);
            }
        }

        return document;
    }

    // The used range, grown to hold the cells the sheet's charts lie over (as Excel prints them).
    private static XlsxRange? PrintedRange(XlsxWorksheet sheet)
    {
        var range = sheet.UsedRange;
        foreach (var cells in sheet.Charts.Select(c => c.Cells))
        {
            range = range is not { } r ? cells : new XlsxRange(Math.Min(r.FirstRow, cells.FirstRow), Math.Min(r.FirstColumn, cells.FirstColumn), Math.Max(r.LastRow, cells.LastRow), Math.Max(r.LastColumn, cells.LastColumn));
        }

        return range;
    }
}
