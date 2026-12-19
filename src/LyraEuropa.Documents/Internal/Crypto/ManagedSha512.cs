// SPDX-License-Identifier: EUPL-1.2
using System.Buffers.Binary;
using System.Numerics;

namespace LyraEuropa.Documents.Internal.Crypto;

/// <summary>SHA-512 and SHA-384 (FIPS 180-4 §6.4 and §6.5), for platforms whose base library does not provide them:
/// one compression, SHA-384 starting from other initial values and keeping the first 48 bytes.</summary>
internal static class ManagedSha512
{
    // §4.2.3: the cube roots of the first 80 primes; §5.3.5: the square roots of the first 8 primes; §5.3.4: of the
    // ninth to sixteenth primes.
    private static readonly ulong[] K = [.. ShaConstants.RootFractions(3, 0, 80, 64).Select(value => (ulong)value)];
    private static readonly ulong[] Initial512 = [.. ShaConstants.RootFractions(2, 0, 8, 64).Select(value => (ulong)value)];
    private static readonly ulong[] Initial384 = [.. ShaConstants.RootFractions(2, 8, 8, 64).Select(value => (ulong)value)];

    public static byte[] Hash512(ReadOnlySpan<byte> data) => Hash(data, Initial512, 64);

    public static byte[] Hash384(ReadOnlySpan<byte> data) => Hash(data, Initial384, 48);

    private static byte[] Hash(ReadOnlySpan<byte> data, ulong[] initial, int length)
    {
        Span<ulong> state = stackalloc ulong[8];
        initial.CopyTo(state);
        Blocks(state, data[..HashPadding.WholeBlocks(data.Length, 128)]);
        Blocks(state, HashPadding.Tail(data, 128, 16, bigEndian: true));
        var digest = new byte[64];
        for (var i = 0; i < 8; i++)
        {
            BinaryPrimitives.WriteUInt64BigEndian(digest.AsSpan(i * 8), state[i]);
        }

        return digest[..length];
    }

    private static void Blocks(Span<ulong> state, ReadOnlySpan<byte> blocks)
    {
        Span<ulong> schedule = stackalloc ulong[80];
        for (var offset = 0; offset < blocks.Length; offset += 128)
        {
            Schedule(blocks.Slice(offset, 128), schedule);
            Compress(state, schedule);
        }
    }

    // §6.4.2 step 1: the message schedule.
    private static void Schedule(ReadOnlySpan<byte> block, Span<ulong> w)
    {
        for (var t = 0; t < 16; t++)
        {
            w[t] = BinaryPrimitives.ReadUInt64BigEndian(block[(t * 8)..]);
        }

        for (var t = 16; t < 80; t++)
        {
            var s0 = BitOperations.RotateRight(w[t - 15], 1) ^ BitOperations.RotateRight(w[t - 15], 8) ^ (w[t - 15] >> 7);
            var s1 = BitOperations.RotateRight(w[t - 2], 19) ^ BitOperations.RotateRight(w[t - 2], 61) ^ (w[t - 2] >> 6);
            w[t] = w[t - 16] + s0 + w[t - 7] + s1;
        }
    }

    // §6.4.2 steps 2 to 4: 80 rounds on the working variables, then added to the hash value.
    private static void Compress(Span<ulong> state, ReadOnlySpan<ulong> w)
    {
        ulong a = state[0], b = state[1], c = state[2], d = state[3], e = state[4], f = state[5], g = state[6], h = state[7];
        for (var t = 0; t < 80; t++)
        {
            var sum1 = BitOperations.RotateRight(e, 14) ^ BitOperations.RotateRight(e, 18) ^ BitOperations.RotateRight(e, 41);
            var t1 = h + sum1 + ((e & f) ^ (~e & g)) + K[t] + w[t];
            var sum0 = BitOperations.RotateRight(a, 28) ^ BitOperations.RotateRight(a, 34) ^ BitOperations.RotateRight(a, 39);
            var t2 = sum0 + ((a & b) ^ (a & c) ^ (b & c));
            (h, g, f, e, d, c, b, a) = (g, f, e, d + t1, c, b, a, t1 + t2);
        }

        state[0] += a;
        state[1] += b;
        state[2] += c;
        state[3] += d;
        state[4] += e;
        state[5] += f;
        state[6] += g;
        state[7] += h;
    }
}
