// SPDX-License-Identifier: EUPL-1.2
using LyraEuropa.Documents.Pdf.Objects;
using LyraEuropa.Documents.Pdf.Reading;
using LyraEuropa.Documents.Pdf.Text;

namespace LyraEuropa.Documents.Pdf.Rendering;

/// <summary>
/// What the image, text and transparency painters draw with: the render context, the object store, the surface and
/// graphics state in force, the shape fill and stroke, and the running of content streams and forms.
/// <see cref="PageRenderer"/> provides it, so the painters depend on this contract and never on the renderer that
/// dispatches the operators to them.
/// </summary>
internal interface IPaintHost
{
    RenderContext Context { get; }

    PdfObjectStore Store { get; }

    Canvas Surface { get; }

    GraphicsState State { get; }

    void Run(byte[] content, PdfDictionary? resources);

    void FillShape(IEnumerable<IReadOnlyList<(double X, double Y)>> polygons, bool evenOdd);

    void StrokePath(List<Polyline> device);

    void RunForm(PdfStream form, PdfDictionary? resources, Matrix? extra = null);

    (double X0, double Y0, double X1, double Y1)? FormBox(PdfStream form);

    void RunOn(Canvas target, GraphicsState state, Matrix? patternBase, Action draw);
}
