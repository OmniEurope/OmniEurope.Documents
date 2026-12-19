// SPDX-License-Identifier: EUPL-1.2
namespace LyraEuropa.Documents.Internal;

/// <summary>Reads codes of a given width from a byte array, most significant bit first (the order of the LZW streams of PDF and TIFF).</summary>
internal static class MsbBits
{
    /// <summary>The next <paramref name="width"/> bits as an integer; <paramref name="bit"/> is the position in bits and moves past them. The caller checks that the bits exist.</summary>
    public static int ReadCode(byte[] data, ref long bit, int width)
    {
        var code = 0;
        for (var i = 0; i < width; i++, bit++)
        {
            code = (code << 1) | ((data[bit >> 3] >> (7 - (int)(bit & 7))) & 1);
        }

        return code;
    }
}
