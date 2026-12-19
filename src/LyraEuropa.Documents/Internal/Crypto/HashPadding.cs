// SPDX-License-Identifier: EUPL-1.2
using System.Buffers.Binary;

namespace LyraEuropa.Documents.Internal.Crypto;

/// <summary>
/// The message padding shared by MD5 (RFC 1321 §3.1 and §3.2) and SHA-2 (FIPS 180-4 §5.1): a 1 bit, zero bits, then
/// the message length in bits in the last bytes of the last block. A hash runs its whole blocks straight from the
/// message, then the one or two blocks of <see cref="Tail"/>.
/// </summary>
internal static class HashPadding
{
    /// <summary>The length of the whole blocks at the start of <paramref name="length"/> bytes.</summary>
    public static int WholeBlocks(int length, int blockSize) => length - (length % blockSize);

    /// <summary>The last partial block of <paramref name="data"/> (possibly empty), the byte 0x80, zeros, and the bit
    /// length in a <paramref name="lengthSize"/>-byte field ending the result (big-endian for SHA-2, little-endian for
    /// MD5); one block, or two when the length no longer fits after the data.</summary>
    public static byte[] Tail(ReadOnlySpan<byte> data, int blockSize, int lengthSize, bool bigEndian)
    {
        var rest = data.Length % blockSize;
        var tail = new byte[rest + 1 + lengthSize <= blockSize ? blockSize : 2 * blockSize];
        data[^rest..].CopyTo(tail);
        tail[rest] = 0x80;

        // A span holds less than 2^31 bytes, so the bit length fits in the low 64 bits of the field.
        var bits = (ulong)data.Length * 8;
        var field = tail.AsSpan(tail.Length - 8);
        if (bigEndian)
        {
            BinaryPrimitives.WriteUInt64BigEndian(field, bits);
        }
        else
        {
            BinaryPrimitives.WriteUInt64LittleEndian(field, bits);
        }

        return tail;
    }
}
