// SPDX-License-Identifier: EUPL-1.2
namespace LyraEuropa.Documents.Internal;

/// <summary>A cubic Bézier curve of four control points.</summary>
internal static class CubicBezier
{
    /// <summary>The point of the curve through <paramref name="p0"/> to <paramref name="p3"/> at parameter <paramref name="t"/> (0 to 1).</summary>
    public static (double X, double Y) At((double X, double Y) p0, (double X, double Y) p1, (double X, double Y) p2, (double X, double Y) p3, double t)
    {
        var u = 1 - t;
        return (
            (u * u * u * p0.X) + (3 * u * u * t * p1.X) + (3 * u * t * t * p2.X) + (t * t * t * p3.X),
            (u * u * u * p0.Y) + (3 * u * u * t * p1.Y) + (3 * u * t * t * p2.Y) + (t * t * t * p3.Y));
    }
}
