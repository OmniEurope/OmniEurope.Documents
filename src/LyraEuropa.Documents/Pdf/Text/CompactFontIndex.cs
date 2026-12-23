// SPDX-License-Identifier: EUPL-1.2
using System.Buffers.Binary;

namespace LyraEuropa.Documents.Pdf.Text;

/// <summary>Finds the parts of a compact (CFF) font without reading its outlines. A damaged font makes both throw an
/// <see cref="IndexOutOfRangeException"/> or an <see cref="ArgumentException"/>.</summary>
internal static class CompactFontIndex
{
    /// <summary>Where the entries of the index at <paramref name="at"/> are; it is moved after the index.</summary>
    public static List<(int Start, int End)> Read(byte[] font, ref int at)
    {
        var count = (font[at] << 8) | font[at + 1];
        at += 2;
        if (count == 0)
        {
            return [];
        }

        var size = font[at++];
        var offsets = at;
        var data = offsets + ((count + 1) * size) - 1;
        var entries = new List<(int, int)>(count);
        var start = data + Offset(font, offsets, size);
        for (var i = 1; i <= count; i++)
        {
            var end = data + Offset(font, offsets + (i * size), size);
            entries.Add((start, end));
            start = end;
        }

        at = start;
        return entries;
    }

    private static int Offset(byte[] font, int at, int size)
    {
        var value = 0;
        for (var k = 0; k < size; k++)
        {
            value = (value << 8) | font[at + k];
        }

        return value;
    }

    // The operators of the dictionaries that lead to the parts of a font.
    public const int Charset = 15;
    public const int Encoding = 16;
    public const int Outlines = 17;
    public const int Private = 18;
    public const int Subroutines = 19;
    public const int OutlineKind = 1206;
    public const int Collection = 1230;
    public const int Fonts = 1236;
    public const int Choices = 1237;

    /// <summary>The operands of each operator of a dictionary that has some; those of two bytes (12 n) are 1200 + n. A number that is not whole
    /// counts as 0: no operator read here takes one.</summary>
    public static Dictionary<int, List<int>> Operands(byte[] font, int at, int end)
    {
        var (found, operands) = (new Dictionary<int, List<int>>(), new List<int>());
        while (at < end)
        {
            var b = font[at++];
            switch (b)
            {
                case <= 21:
                    var key = b == 12 ? 1200 + font[at++] : b;
                    if (operands.Count > 0)
                    {
                        found[key] = operands;
                    }

                    operands = [];
                    break;
                case 28:
                    operands.Add(BinaryPrimitives.ReadInt16BigEndian(font.AsSpan(at)));
                    at += 2;
                    break;
                case 29:
                    operands.Add(BinaryPrimitives.ReadInt32BigEndian(font.AsSpan(at)));
                    at += 4;
                    break;
                case 30:
                    // A real number: half bytes to the first that is 15.
                    while (font[at] >> 4 != 15 && (font[at] & 15) != 15)
                    {
                        at++;
                    }

                    at++;
                    operands.Add(0);
                    break;
                case <= 246:
                    operands.Add(b - 139);
                    break;
                case <= 250:
                    operands.Add(((b - 247) * 256) + font[at++] + 108);
                    break;
                default:
                    operands.Add((-(b - 251) * 256) - font[at++] - 108);
                    break;
            }
        }

        return found;
    }
}
