// SPDX-License-Identifier: EUPL-1.2
using LyraEuropa.Documents.Imaging;
using LyraEuropa.Documents.Pdf;
using LyraEuropa.Documents.Pdf.Rendering;

namespace LyraEuropa.Documents.Tests.Pdf;

/// <summary>Renders the first page of a test PDF at 72 dpi and reads its pixels, for the rendering tests.</summary>
internal static class RenderedPixels
{
    /// <summary>A one-page PDF built from a raw content stream (<see cref="RawPdf.Page"/>), rendered.</summary>
    public static RasterImage Render(string content, string resources = "", string pageExtra = "", params object[] objects) =>
        RenderFirstPage(RawPdf.Page(content, resources, pageExtra, objects));

    public static RasterImage RenderFirstPage(byte[] pdf) =>
        PdfRenderer.Render(PdfDocument.Open(pdf).GetPage(1), new PdfRenderOptions { Dpi = 72 }).Image;

    public static (int R, int G, int B) Pixel(RasterImage image, int x, int y)
    {
        var (r, g, b, _) = image.GetRgba(x, y);
        return (r, g, b);
    }
}

/// <summary>Two colours are equal when each channel differs by at most <paramref name="tolerance"/>.</summary>
internal sealed class NearColour(int tolerance) : IEqualityComparer<(int R, int G, int B)>
{
    public bool Equals((int R, int G, int B) x, (int R, int G, int B) y) =>
        Math.Abs(x.R - y.R) <= tolerance && Math.Abs(x.G - y.G) <= tolerance && Math.Abs(x.B - y.B) <= tolerance;

    public int GetHashCode((int R, int G, int B) obj) => 0;
}
