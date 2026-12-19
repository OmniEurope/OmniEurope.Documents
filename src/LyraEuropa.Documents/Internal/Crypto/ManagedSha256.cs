// SPDX-License-Identifier: EUPL-1.2
using System.Buffers.Binary;
using System.Numerics;

namespace LyraEuropa.Documents.Internal.Crypto;

/// <summary>SHA-256 (FIPS 180-4 §6.2), for platforms whose base library does not provide it.</summary>
internal static class ManagedSha256
{
    // §4.2.2: the cube roots of the first 64 primes; §5.3.3: the square roots of the first 8 primes.
    private static readonly uint[] K = [.. ShaConstants.RootFractions(3, 0, 64, 32).Select(value => (uint)value)];
    private static readonly uint[] Initial = [.. ShaConstants.RootFractions(2, 0, 8, 32).Select(value => (uint)value)];

    public static byte[] Hash(ReadOnlySpan<byte> data)
    {
        Span<uint> state = stackalloc uint[8];
        Initial.CopyTo(state);
        Blocks(state, data[..HashPadding.WholeBlocks(data.Length, 64)]);
        Blocks(state, HashPadding.Tail(data, 64, 8, bigEndian: true));
        var digest = new byte[32];
        for (var i = 0; i < 8; i++)
        {
            BinaryPrimitives.WriteUInt32BigEndian(digest.AsSpan(i * 4), state[i]);
        }

        return digest;
    }

    private static void Blocks(Span<uint> state, ReadOnlySpan<byte> blocks)
    {
        Span<uint> schedule = stackalloc uint[64];
        for (var offset = 0; offset < blocks.Length; offset += 64)
        {
            Schedule(blocks.Slice(offset, 64), schedule);
            Compress(state, schedule);
        }
    }

    // §6.2.2 step 1: the message schedule.
    private static void Schedule(ReadOnlySpan<byte> block, Span<uint> w)
    {
        for (var t = 0; t < 16; t++)
        {
            w[t] = BinaryPrimitives.ReadUInt32BigEndian(block[(t * 4)..]);
        }

        for (var t = 16; t < 64; t++)
        {
            var s0 = BitOperations.RotateRight(w[t - 15], 7) ^ BitOperations.RotateRight(w[t - 15], 18) ^ (w[t - 15] >> 3);
            var s1 = BitOperations.RotateRight(w[t - 2], 17) ^ BitOperations.RotateRight(w[t - 2], 19) ^ (w[t - 2] >> 10);
            w[t] = w[t - 16] + s0 + w[t - 7] + s1;
        }
    }

    // §6.2.2 steps 2 to 4: 64 rounds on the working variables, then added to the hash value.
    private static void Compress(Span<uint> state, ReadOnlySpan<uint> w)
    {
        uint a = state[0], b = state[1], c = state[2], d = state[3], e = state[4], f = state[5], g = state[6], h = state[7];
        for (var t = 0; t < 64; t++)
        {
            var sum1 = BitOperations.RotateRight(e, 6) ^ BitOperations.RotateRight(e, 11) ^ BitOperations.RotateRight(e, 25);
            var t1 = h + sum1 + ((e & f) ^ (~e & g)) + K[t] + w[t];
            var sum0 = BitOperations.RotateRight(a, 2) ^ BitOperations.RotateRight(a, 13) ^ BitOperations.RotateRight(a, 22);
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
