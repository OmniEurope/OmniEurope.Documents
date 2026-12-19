// SPDX-License-Identifier: EUPL-1.2
namespace LyraEuropa.Documents.Pdf.Text;

/// <summary>The text state parameters of a content stream (ISO 32000-1 §9.3), set by <c>Tc</c>, <c>Tw</c>, <c>Tz</c>, <c>TL</c>, <c>Tf</c>, <c>Tr</c> and <c>Ts</c>.</summary>
internal abstract record PdfTextParameters
{
    public double FontSize { get; set; } = 1;

    public double CharSpacing { get; set; }

    public double WordSpacing { get; set; }

    public double HorizontalScale { get; set; } = 1;

    public double Leading { get; set; }

    public double Rise { get; set; }

    /// <summary>The text rendering mode (Tr): 0 fill, 1 stroke, 2 both, 3 invisible, 4 to 7 as 0 to 3 and clip.</summary>
    public int RenderMode { get; set; }
}

/// <summary>The text state of a reader that follows glyph positions: the text parameters, the current transformation and text matrices, and the font.</summary>
internal abstract record PdfTextPosition : PdfTextParameters
{
    public Matrix Ctm { get; set; } = Matrix.Identity;

    public Matrix Tm { get; set; } = Matrix.Identity;

    public Matrix Tlm { get; set; } = Matrix.Identity;

    public PdfFontDecoder? Font { get; set; }

    /// <summary>Starts a new line moved by (<paramref name="tx"/>, <paramref name="ty"/>) from the start of the current one (<c>Td</c>).</summary>
    public void MoveLine(double tx, double ty)
    {
        Tlm = new Matrix(1, 0, 0, 1, tx, ty).Multiply(Tlm);
        Tm = Tlm;
    }

    /// <summary>Moves along the line by <paramref name="tx"/> in text space.</summary>
    public void Advance(double tx) => Tm = new Matrix(1, 0, 0, 1, tx, 0).Multiply(Tm);
}
