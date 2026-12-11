// SPDX-License-Identifier: EUPL-1.2
using OmniEurope.Documents.Pdf;
using OmniEurope.Documents.Pdf.Layout;
using OmniEurope.Documents.Pdf.Text;

namespace OmniEurope.Documents.Conversion.PdfImport;

/// <summary>Something of a page the document receives, with where it stands (user space).</summary>
internal abstract record PdfPageItem(PdfRectangle Box);

/// <summary>A block of text, written as a paragraph or a heading.</summary>
internal sealed record PdfBlockItem(PdfTextBlock Block) : PdfPageItem(Block.BoundingBox);

/// <summary>A table: its rows of cells (one block per cell) and the left edges of its
/// columns.</summary>
internal sealed record PdfTableItem(IReadOnlyList<IReadOnlyList<PdfTextBlock>> Rows, IReadOnlyList<double> ColumnLefts, PdfRectangle Bounds) : PdfPageItem(Bounds);

/// <summary>A picture drawn on the page.</summary>
internal sealed record PdfImageItem(PdfPageImage Image) : PdfPageItem(Image.Bounds);

/// <summary>Puts the text of a page and its pictures in one reading order.</summary>
internal static class PdfPageItems
{
    /// <summary>The blocks (tables rebuilt when <paramref name="detectTables"/>) in reading order, each picture
    /// before the first item that starts below its top edge, preferring an item under it.</summary>
    public static List<PdfPageItem> Build(IReadOnlyList<PdfTextBlock> blocks, IEnumerable<PdfPageImage> images, PdfRectangle crop, bool detectTables)
    {
        var items = detectTables
            ? PdfTableDetector.Detect(blocks)
            : blocks.SelectMany(PdfTableDetector.SplitBySize).Select(b => (PdfPageItem)new PdfBlockItem(b)).ToList();
        var placed = images.Where(i => IsVisible(i.Bounds, crop))
            .Select((image, order) => (Index: InsertionIndex(items, image.Bounds), Order: order, Item: (PdfPageItem)new PdfImageItem(image)))
            .OrderBy(p => p.Index).ThenBy(p => p.Order).ToList();
        for (var i = placed.Count - 1; i >= 0; i--)
        {
            items.Insert(placed[i].Index, placed[i].Item);
        }

        return items;
    }

    // An image with some area that lies at least partly on the visible page.
    private static bool IsVisible(PdfRectangle box, PdfRectangle crop) =>
        box.Width >= 1 && box.Height >= 1 && box.Right > crop.Left && box.Left < crop.Right && box.Top > crop.Bottom && box.Bottom < crop.Top;

    private static int InsertionIndex(List<PdfPageItem> items, PdfRectangle image)
    {
        var below = items.FindIndex(i => i.Box.Top <= image.Top + 1 && Overlaps(i.Box, image));
        if (below >= 0)
        {
            return below;
        }

        var anyBelow = items.FindIndex(i => i.Box.Top <= image.Top + 1);
        return anyBelow >= 0 ? anyBelow : items.Count;
    }

    private static bool Overlaps(PdfRectangle a, PdfRectangle b) => Math.Min(a.Right, b.Right) > Math.Max(a.Left, b.Left);
}
