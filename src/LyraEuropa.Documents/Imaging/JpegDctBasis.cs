// SPDX-License-Identifier: EUPL-1.2
namespace LyraEuropa.Documents.Imaging;

/// <summary>The 8-point DCT basis shared by the forward and the inverse transform.</summary>
internal static class JpegDctBasis
{
    /// <summary>Row <c>u</c>, column <c>x</c> at <c>u * 8 + x</c>: cos((2x + 1) u pi / 16) scaled by C(u) / 2, with C(0) = 1/sqrt(2).</summary>
    public static readonly float[] Values = Build();

    private static float[] Build()
    {
        var basis = new float[64];
        for (var u = 0; u < 8; u++)
        {
            var scale = u == 0 ? 1 / Math.Sqrt(2) : 1;
            for (var x = 0; x < 8; x++)
            {
                basis[(u * 8) + x] = (float)(scale / 2 * Math.Cos(((2 * x) + 1) * u * Math.PI / 16));
            }
        }

        return basis;
    }
}
