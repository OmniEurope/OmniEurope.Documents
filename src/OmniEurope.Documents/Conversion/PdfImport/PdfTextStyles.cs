// SPDX-License-Identifier: EUPL-1.2
using OmniEurope.Documents.Pdf.Layout;

namespace OmniEurope.Documents.Conversion.PdfImport;

/// <summary>
/// The body size of a document (the size most of its letters are printed in) and its heading levels: a short
/// block clearly larger than the body is a heading, its level the rank of its size among such blocks (largest
/// first); a single short bold line of body size, not ending a sentence, is a heading one level below them.
/// </summary>
internal sealed class PdfTextStyles
{
    private const double HeadingRatio = 1.15;
    private const int MaxHeadingLines = 3;
    private const int MaxHeadingLength = 200;
    private const int MaxBoldHeadingLength = 80;
    private readonly List<double> _headingSizes;

    private PdfTextStyles(double bodySize, List<double> headingSizes)
    {
        BodySize = bodySize;
        _headingSizes = headingSizes;
    }

    /// <summary>The size of the body text in points (11 when the document has no text).</summary>
    public double BodySize { get; }

    public static PdfTextStyles Of(IEnumerable<PdfTextBlock> blocks)
    {
        var list = blocks.SelectMany(PdfTableDetector.SplitBySize).ToList();
        var letters = list.SelectMany(b => b.Lines).SelectMany(l => l.Words).SelectMany(w => w.Letters).ToList();
        var body = letters.Count == 0 ? 11 : letters.GroupBy(l => Round(l.FontSize)).MaxBy(g => g.Count())!.Key;
        var headings = list.Where(b => IsLargeHeading(b, body)).Select(b => Round(b.FontSize)).Distinct().OrderDescending().ToList();
        return new PdfTextStyles(body, headings);
    }

    /// <summary>The heading level of a block, 1 to 6, or 0 for body text.</summary>
    public int HeadingLevel(PdfTextBlock block)
    {
        if (IsLargeHeading(block, BodySize))
        {
            return Math.Min(_headingSizes.IndexOf(Round(block.FontSize)) + 1, 6);
        }

        return IsBoldHeading(block, BodySize) ? Math.Min(_headingSizes.Count + 1, 6) : 0;
    }

    /// <summary>The size to set on a run of <paramref name="size"/> points: null when it is the body size.</summary>
    public double? RunSize(double size) => Math.Abs(Round(size) - BodySize) >= 0.5 ? Round(size) : null;

    private static bool IsLargeHeading(PdfTextBlock block, double body) =>
        block.FontSize >= body * HeadingRatio && block.Lines.Count <= MaxHeadingLines && block.Text.Length <= MaxHeadingLength;

    private static bool IsBoldHeading(PdfTextBlock block, double body)
    {
        var text = block.Text.TrimEnd();
        return block.Lines.Count == 1 && text.Length is > 0 and <= MaxBoldHeadingLength && Round(block.FontSize) >= body
            && block.Lines[0].Words.All(w => w.IsBold) && !".,;".Contains(text[^1], StringComparison.Ordinal);
    }

    // Sizes compared to the half point.
    private static double Round(double size) => Math.Round(size * 2, MidpointRounding.AwayFromZero) / 2;
}
