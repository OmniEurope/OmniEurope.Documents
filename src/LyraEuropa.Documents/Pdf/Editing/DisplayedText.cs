// SPDX-License-Identifier: EUPL-1.2
using LyraEuropa.Documents.Pdf.Objects;
using LyraEuropa.Documents.Pdf.Text;

namespace LyraEuropa.Documents.Pdf.Editing;

/// <summary>The text state of a content being written again: it tells the text nobody sees, and the place of what comes after it.</summary>
internal sealed record DisplayedText : PdfTextParameters
{
    public PdfDictionary? Font { get; set; }

    /// <summary>How opaque the inside of the letters is: 0 for nothing to see.</summary>
    public double FillAlpha { get; set; } = 1;

    /// <summary>How opaque the outline of the letters is.</summary>
    public double StrokeAlpha { get; set; } = 1;

    /// <summary>Whether letters leave no paint. Those that also clip what is drawn after them (modes 4 to 7) are seen by it.</summary>
    public bool IsUnpainted => RenderMode switch
    {
        0 => FillAlpha == 0,
        1 => StrokeAlpha == 0,
        2 => FillAlpha == 0 && StrokeAlpha == 0,
        _ => RenderMode == 3,
    };

    /// <summary>Whether letters that are filled have no width or no height.</summary>
    public bool IsFlat => RenderMode == 0 && FontSize * HorizontalScale == 0;

    /// <summary>Whether a drawing that starts with this state may hold a text nobody sees because of it.</summary>
    public bool Hides => RenderMode == 3 || FillAlpha == 0 || StrokeAlpha == 0;
}
