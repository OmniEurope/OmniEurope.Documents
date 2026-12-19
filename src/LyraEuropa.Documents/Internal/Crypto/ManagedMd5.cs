// SPDX-License-Identifier: EUPL-1.2
using System.Buffers.Binary;
using System.Numerics;

namespace LyraEuropa.Documents.Internal.Crypto;

/// <summary>
/// The MD5 message digest (RFC 1321), for platforms whose base library refuses it (the browser). MD5 is broken for
/// collision resistance; the package uses it only where the PDF standard security handler (revisions 2 to 4)
/// requires it to derive keys.
/// </summary>
internal static class ManagedMd5
{
    // RFC 1321 §3.4: T[i] is the integer part of 2^32 * abs(sin(i + 1)), i in radians.
    private static readonly uint[] T =
    [
        0xD76AA478, 0xE8C7B756, 0x242070DB, 0xC1BDCEEE, 0xF57C0FAF, 0x4787C62A, 0xA8304613, 0xFD469501,
        0x698098D8, 0x8B44F7AF, 0xFFFF5BB1, 0x895CD7BE, 0x6B901122, 0xFD987193, 0xA679438E, 0x49B40821,
        0xF61E2562, 0xC040B340, 0x265E5A51, 0xE9B6C7AA, 0xD62F105D, 0x02441453, 0xD8A1E681, 0xE7D3FBC8,
        0x21E1CDE6, 0xC33707D6, 0xF4D50D87, 0x455A14ED, 0xA9E3E905, 0xFCEFA3F8, 0x676F02D9, 0x8D2A4C8A,
        0xFFFA3942, 0x8771F681, 0x6D9D6122, 0xFDE5380C, 0xA4BEEA44, 0x4BDECFA9, 0xF6BB4B60, 0xBEBFBC70,
        0x289B7EC6, 0xEAA127FA, 0xD4EF3085, 0x04881D05, 0xD9D4D039, 0xE6DB99E5, 0x1FA27CF8, 0xC4AC5665,
        0xF4292244, 0x432AFF97, 0xAB9423A7, 0xFC93A039, 0x655B59C3, 0x8F0CCC92, 0xFFEFF47D, 0x85845DD1,
        0x6FA87E4F, 0xFE2CE6E0, 0xA3014314, 0x4E0811A1, 0xF7537E82, 0xBD3AF235, 0x2AD7D2BB, 0xEB86D391,
    ];

    // The left rotations of each round, four per round of sixteen operations.
    private static readonly int[] Shifts = [7, 12, 17, 22, 5, 9, 14, 20, 4, 11, 16, 23, 6, 10, 15, 21];

    public static byte[] Hash(ReadOnlySpan<byte> data)
    {
        Span<uint> state = [0x67452301, 0xEFCDAB89, 0x98BADCFE, 0x10325476];
        Blocks(state, data[..HashPadding.WholeBlocks(data.Length, 64)]);
        Blocks(state, HashPadding.Tail(data, 64, 8, bigEndian: false));
        var digest = new byte[16];
        for (var i = 0; i < 4; i++)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(digest.AsSpan(i * 4), state[i]);
        }

        return digest;
    }

    private static void Blocks(Span<uint> state, ReadOnlySpan<byte> blocks)
    {
        Span<uint> words = stackalloc uint[16];
        for (var offset = 0; offset < blocks.Length; offset += 64)
        {
            for (var i = 0; i < 16; i++)
            {
                words[i] = BinaryPrimitives.ReadUInt32LittleEndian(blocks[(offset + (i * 4))..]);
            }

            Compress(state, words);
        }
    }

    // RFC 1321 §3.4: four rounds of sixteen operations a = b + ((a + F(b, c, d) + X[k] + T[i]) <<< s).
    private static void Compress(Span<uint> state, ReadOnlySpan<uint> words)
    {
        uint a = state[0], b = state[1], c = state[2], d = state[3];
        for (var i = 0; i < 64; i++)
        {
            var (f, k) = Function(i, b, c, d);
            var rotated = BitOperations.RotateLeft(a + f + words[k] + T[i], Shifts[((i >> 4) << 2) | (i & 3)]);
            (a, b, c, d) = (d, b + rotated, b, c);
        }

        state[0] += a;
        state[1] += b;
        state[2] += c;
        state[3] += d;
    }

    // The auxiliary function of the round and the index of the message word operation i reads.
    private static (uint Value, int Word) Function(int i, uint b, uint c, uint d) => (i >> 4) switch
    {
        0 => ((b & c) | (~b & d), i),
        1 => ((b & d) | (c & ~d), ((5 * i) + 1) & 15),
        2 => (b ^ c ^ d, ((3 * i) + 5) & 15),
        _ => (c ^ (b | ~d), (7 * i) & 15),
    };
}
