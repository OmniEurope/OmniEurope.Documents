// SPDX-License-Identifier: EUPL-1.2
using LyraEuropa.Documents.Fonts;
using LyraEuropa.Documents.Pdf.Writing;

namespace LyraEuropa.Documents.Pdf.Editing;

/// <summary>What <see cref="PdfStamper.AddText"/>, <see cref="PdfStamper.StampImage"/> and
/// <see cref="PdfStamper.Watermark"/> share: the pages drawn on, the opacity and how the file is written.</summary>
public abstract record PdfOverlayOptions
{
    /// <summary>The 1-based pages drawn on; every page when null. A number outside the document throws
    /// <see cref="ArgumentOutOfRangeException"/>.</summary>
    public IReadOnlyCollection<int>? Pages { get; init; }

    /// <summary>Opacity from 0 to 1. Default 1 (0.3 for a watermark).</summary>
    public double Opacity { get; init; } = 1;

    /// <summary>The same choice as <see cref="PdfStampOptions.Incremental"/>, by the same mechanism. True (the default)
    /// appends an incremental update: the original bytes stay in front and signatures stay valid, but cutting the file
    /// after its first end-of-file marker gives the unstamped document back. False rewrites the whole stamped file
    /// losslessly without its earlier revisions (as <see cref="PdfCompressor.Compress"/> does; the outline, forms and
    /// other document-level structures are kept): the unstamped pages can no longer be recovered, and any signature is
    /// no longer valid. Either way, encrypted and damaged files are refused with <see cref="NotSupportedException"/>.</summary>
    public bool Incremental { get; init; } = true;

    /// <summary>The fonts text is drawn with; the bundled fonts when null.</summary>
    public FontLibrary? Fonts { get; init; }
}

/// <summary>Options of <see cref="PdfStamper.AddText"/>.</summary>
public sealed record PdfTextOverlayOptions : PdfOverlayOptions
{
    /// <summary>Font. Default Liberation Sans.</summary>
    public PdfFont Font { get; init; } = PdfFont.Sans;

    /// <summary>Size in points. Default 12.</summary>
    public double Size { get; init; } = 12;

    /// <summary>Colour. Default black.</summary>
    public PdfColor Color { get; init; } = PdfColor.Black;

    /// <summary>Degrees counter-clockwise around the start of the baseline. Default 0.</summary>
    public double Rotation { get; init; }
}

/// <summary>A predefined place on a page, inside its margin.</summary>
public enum PdfPageAnchor
{
    /// <summary>Top left corner.</summary>
    TopLeft,

    /// <summary>Top edge, centred horizontally.</summary>
    Top,

    /// <summary>Top right corner.</summary>
    TopRight,

    /// <summary>Left edge, centred vertically.</summary>
    Left,

    /// <summary>Centre of the page.</summary>
    Center,

    /// <summary>Right edge, centred vertically.</summary>
    Right,

    /// <summary>Bottom left corner.</summary>
    BottomLeft,

    /// <summary>Bottom edge, centred horizontally.</summary>
    Bottom,

    /// <summary>Bottom right corner.</summary>
    BottomRight,
}

/// <summary>Options of <see cref="PdfStamper.StampImage"/>. Coordinates are those of a <see cref="PdfCanvas"/>: points
/// from the top left corner of the page's crop box, before page rotation.</summary>
public sealed record PdfImageStampOptions : PdfOverlayOptions
{
    /// <summary>Left edge of the image; with <see cref="Y"/> it replaces <see cref="Anchor"/>.</summary>
    public double? X { get; init; }

    /// <summary>Top edge of the image; with <see cref="X"/> it replaces <see cref="Anchor"/>.</summary>
    public double? Y { get; init; }

    /// <summary>Width in points. When only one of width and height is given the other keeps the image's proportions;
    /// with neither, the image's natural size (its resolution, 96 dpi when it has none).</summary>
    public double? Width { get; init; }

    /// <summary>Height in points (see <see cref="Width"/>).</summary>
    public double? Height { get; init; }

    /// <summary>Where the image goes when <see cref="X"/> and <see cref="Y"/> are not both given. Default the centre.</summary>
    public PdfPageAnchor Anchor { get; init; } = PdfPageAnchor.Center;

    /// <summary>Distance kept from the page edges by <see cref="Anchor"/>, in points. Default 36.</summary>
    public double Margin { get; init; } = 36;
}

/// <summary>Options of <see cref="PdfStamper.Watermark"/>.</summary>
public sealed record PdfWatermarkOptions : PdfOverlayOptions
{
    /// <summary>Creates the default options: bold sans, gray, 45 degrees, opacity 0.3, over the content.</summary>
    public PdfWatermarkOptions() => Opacity = 0.3;

    /// <summary>Font. Default bold Liberation Sans.</summary>
    public PdfFont Font { get; init; } = PdfFont.Sans.AsBold();

    /// <summary>Size in points; when null the text spans about 80 % of the page along its angle.</summary>
    public double? Size { get; init; }

    /// <summary>Colour. Default gray.</summary>
    public PdfColor Color { get; init; } = PdfColor.Gray;

    /// <summary>Degrees counter-clockwise. Default 45 (bottom left to top right).</summary>
    public double Angle { get; init; } = 45;

    /// <summary>Draws the text under the page's content instead of over it (an opaque background painted by the page
    /// then hides it).</summary>
    public bool Behind { get; init; }
}
