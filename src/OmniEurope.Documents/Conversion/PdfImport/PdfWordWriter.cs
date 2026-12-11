// SPDX-License-Identifier: EUPL-1.2
using System.Globalization;
using OmniEurope.Documents.Pdf;
using OmniEurope.Documents.Pdf.Layout;
using OmniEurope.Documents.Pdf.Text;
using OmniEurope.Documents.Word;

namespace OmniEurope.Documents.Conversion.PdfImport;

/// <summary>Writes the pages of a PDF into a new Word document, page after page.</summary>
internal sealed class PdfWordWriter(PdfWordOptions options, CancellationToken cancellationToken)
{
    private readonly WordDocument _document = new();
    private readonly List<int> _scanned = [];
    private readonly List<int> _recognized = [];
    private PdfTextStyles _styles = null!;

    public PdfWordResult Write(PdfDocument pdf)
    {
        var layouts = Analyze(pdf);
        _styles = PdfTextStyles.Of(layouts.Where(l => !l.IsScanned).SelectMany(l => l.Blocks).Where(b => !b.IsDecoration));
        for (var i = 0; i < layouts.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (i > 0 && options.PageBreaks)
            {
                _document.AddPageBreak();
            }

            WritePage(layouts[i]);
        }

        var gaps = _document.GapDetails;
        return new PdfWordResult(_document, gaps.Select(g => g.Message).ToList())
        {
            GapDetails = gaps,
            ScannedPages = _scanned,
            RecognizedPages = _recognized,
        };
    }

    // The layout of every page, decoration flagged across the document.
    private List<PdfPageLayout> Analyze(PdfDocument pdf)
    {
        var pages = new List<PdfPageLayout>(pdf.PageCount);
        foreach (var page in pdf.Pages)
        {
            cancellationToken.ThrowIfCancellationRequested();
            pages.Add(PdfLayoutAnalyzer.AnalyzePage(page));
        }

        return Decorations.Mark(pages);
    }

    private void WritePage(PdfPageLayout layout)
    {
        if (layout.IsScanned)
        {
            WriteScanned(layout.Page);
            return;
        }

        var blocks = layout.Blocks.Where(b => options.KeepDecorations || !b.IsDecoration).ToList();
        foreach (var item in PdfPageItems.Build(blocks, layout.Page.Images, layout.Page.CropBox, options.DetectTables))
        {
            Write(item, layout.Page);
        }
    }

    private void Write(PdfPageItem item, PdfPage page)
    {
        switch (item)
        {
            case PdfBlockItem block:
                _document.Body.Add(PdfParagraphBuilder.Build(block.Block, _styles, allowHeading: true));
                break;
            case PdfTableItem table:
                _document.Body.Add(Table(table));
                break;
            case PdfImageItem image:
                WriteImage(image.Image, page);
                break;
        }
    }

    // A scanned page: its text read by the recognizer when there is one, else its pictures kept and the page reported.
    private void WriteScanned(PdfPage page)
    {
        _scanned.Add(page.Number);
        var number = page.Number.ToString(CultureInfo.InvariantCulture);
        if (options.TextRecognizer is { } recognize)
        {
            _recognized.Add(page.Number);
            _document.AddGap(DocumentGap.Of(PdfWordGapCodes.PdfToWordRecognizedPage, number));
            foreach (var text in PdfRecognizedParagraphs.Join(recognize(page, cancellationToken)))
            {
                _document.Body.Add(new WordParagraph(text));
            }

            return;
        }

        _document.AddGap(DocumentGap.Of(PdfWordGapCodes.PdfToWordScannedPage, number));
        foreach (var image in page.Images)
        {
            WriteImage(image, page);
        }
    }

    private void WriteImage(PdfPageImage image, PdfPage page)
    {
        var png = image.ToPng();
        if (png is null)
        {
            _document.AddGap(DocumentGap.Of(PdfWordGapCodes.PdfToWordImageUnreadable, page.Number.ToString(CultureInfo.InvariantCulture)));
            return;
        }

        var setup = _document.Sections[^1].Page;
        var room = (Width: setup.ContentWidth, Height: setup.Height - setup.MarginTop - setup.MarginBottom);
        var scale = Math.Min(1, Math.Min(room.Width / image.Bounds.Width, room.Height / image.Bounds.Height));
        _document.Body.Add(new WordParagraph().Add(new WordPicture(WordImage.FromBytes(png), image.Bounds.Width * scale, image.Bounds.Height * scale)));
    }

    private WordTable Table(PdfTableItem item)
    {
        var table = new WordTable(ColumnWidths(item));
        foreach (var cells in item.Rows)
        {
            var row = new WordTableRow();
            foreach (var cell in cells)
            {
                var wordCell = new WordTableCell();
                wordCell.Blocks.Add(PdfParagraphBuilder.Build(cell, _styles, allowHeading: false));
                row.Cells.Add(wordCell);
            }

            table.Rows.Add(row);
        }

        return table;
    }

    // Each column as wide as the space to the next one, the last to the table's right edge; scaled down to the page.
    private List<double> ColumnWidths(PdfTableItem item)
    {
        var lefts = item.ColumnLefts;
        var widths = lefts.Select((left, i) => Math.Max((i + 1 < lefts.Count ? lefts[i + 1] : item.Bounds.Right + 6) - left, 12)).ToList();
        var scale = Math.Min(1, _document.Sections[^1].Page.ContentWidth / widths.Sum());
        return widths.Select(w => w * scale).ToList();
    }
}

/// <summary>Groups the lines a recognizer read into paragraphs: a line goes on the paragraph above it when it starts
/// less than a line below it and overlaps it across the page.</summary>
internal static class PdfRecognizedParagraphs
{
    public static List<string> Join(IReadOnlyList<PdfRecognizedLine>? lines)
    {
        var paragraphs = new List<string>();
        PdfRecognizedLine? previous = null;
        foreach (var line in (lines ?? []).Where(l => !string.IsNullOrWhiteSpace(l.Text)).OrderByDescending(l => l.BoundingBox.Top).ThenBy(l => l.BoundingBox.Left))
        {
            var text = line.Text.Trim();
            if (previous is not null && Continues(previous.BoundingBox, line.BoundingBox))
            {
                paragraphs[^1] = PdfParagraphBuilder.Join(paragraphs[^1], text);
            }
            else
            {
                paragraphs.Add(text);
            }

            previous = line;
        }

        return paragraphs;
    }

    private static bool Continues(PdfRectangle above, PdfRectangle line) =>
        above.Bottom - line.Top <= Math.Max(above.Height, 1) * 0.8 && Math.Min(above.Right, line.Right) > Math.Max(above.Left, line.Left);
}
