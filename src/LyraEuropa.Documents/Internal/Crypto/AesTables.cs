// SPDX-License-Identifier: EUPL-1.2
namespace LyraEuropa.Documents.Internal.Crypto;

/// <summary>
/// The lookup tables of the AES block cipher (FIPS-197), computed once from their definition rather than written
/// out: the S-box is the multiplicative inverse in GF(2^8) (modulo x^8 + x^4 + x^3 + x + 1) followed by the affine
/// transformation of FIPS-197 §5.1.1; each round table entry combines the S-box with one column of MixColumns
/// (§5.1.3) or InvMixColumns (§5.3.3), as a big-endian 32-bit column.
/// </summary>
internal static class AesTables
{
    /// <summary>The S-box of SubBytes.</summary>
    public static readonly byte[] SBox = BuildSBox();

    /// <summary>The inverse S-box of InvSubBytes.</summary>
    public static readonly byte[] InverseSBox = Invert(SBox);

    /// <summary>For a byte x, the column {02}S[x], S[x], S[x], {03}S[x]: SubBytes then MixColumns of one byte.</summary>
    public static readonly uint[] Encrypt = BuildColumns(SBox, 2, 1, 1, 3);

    /// <summary>For a byte x, the column {0e}I[x], {09}I[x], {0d}I[x], {0b}I[x] with I the inverse S-box.</summary>
    public static readonly uint[] Decrypt = BuildColumns(InverseSBox, 14, 9, 13, 11);

    /// <summary>Multiplication by x ({02}) in GF(2^8), the xtime of FIPS-197 §4.2.1.</summary>
    public static byte Times2(byte value) => (byte)((value << 1) ^ ((value & 0x80) != 0 ? 0x1B : 0));

    /// <summary>Multiplication in GF(2^8) by shifts and conditional additions (FIPS-197 §4.2).</summary>
    public static byte Multiply(byte a, byte b)
    {
        byte product = 0;
        for (; b != 0; b >>= 1)
        {
            product ^= (b & 1) != 0 ? a : (byte)0;
            a = Times2(a);
        }

        return product;
    }

    private static byte[] BuildSBox()
    {
        // Powers of the generator {03} give the logarithm table, from which every non-zero element has its inverse.
        var exp = new byte[255];
        var log = new byte[256];
        byte power = 1;
        for (var i = 0; i < 255; i++)
        {
            exp[i] = power;
            log[power] = (byte)i;
            power ^= Times2(power);
        }

        var box = new byte[256];
        for (var a = 0; a < 256; a++)
        {
            var inverse = a == 0 ? (byte)0 : exp[(255 - log[a]) % 255];
            box[a] = Affine(inverse);
        }

        return box;
    }

    // FIPS-197 §5.1.1: b XOR its rotations by 1 to 4 bits XOR {63}.
    private static byte Affine(byte b) =>
        (byte)(b ^ RotateLeft(b, 1) ^ RotateLeft(b, 2) ^ RotateLeft(b, 3) ^ RotateLeft(b, 4) ^ 0x63);

    private static byte RotateLeft(byte b, int count) => (byte)((b << count) | (b >> (8 - count)));

    private static byte[] Invert(byte[] box)
    {
        var inverse = new byte[256];
        for (var i = 0; i < 256; i++)
        {
            inverse[box[i]] = (byte)i;
        }

        return inverse;
    }

    private static uint[] BuildColumns(byte[] box, byte f0, byte f1, byte f2, byte f3)
    {
        var table = new uint[256];
        for (var i = 0; i < 256; i++)
        {
            var s = box[i];
            table[i] = ((uint)Multiply(s, f0) << 24) | ((uint)Multiply(s, f1) << 16) | ((uint)Multiply(s, f2) << 8) | Multiply(s, f3);
        }

        return table;
    }
}
