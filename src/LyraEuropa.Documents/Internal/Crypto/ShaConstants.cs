// SPDX-License-Identifier: EUPL-1.2
using System.Numerics;

namespace LyraEuropa.Documents.Internal.Crypto;

/// <summary>
/// The constants of SHA-256, SHA-384 and SHA-512 (FIPS 180-4 §4.2 and §5.3), computed exactly from their definition
/// rather than written out: the first 32 or 64 bits of the fractional parts of the square roots (initial hash
/// values) or cube roots (round constants) of the first prime numbers, by integer roots on big integers.
/// </summary>
internal static class ShaConstants
{
    /// <summary>The first <paramref name="bits"/> fraction bits of the <paramref name="degree"/>-th roots of the
    /// primes numbered <paramref name="first"/> (0 for 2) to <paramref name="first"/> + <paramref name="count"/> - 1.</summary>
    public static BigInteger[] RootFractions(int degree, int first, int count, int bits)
    {
        var mask = (BigInteger.One << bits) - 1;
        return [.. Primes(first + count).Skip(first).Select(prime => IntegerRoot(new BigInteger(prime) << (bits * degree), degree) & mask)];
    }

    private static List<int> Primes(int count)
    {
        var primes = new List<int>(count);
        for (var candidate = 2; primes.Count < count; candidate++)
        {
            if (primes.TrueForAll(prime => candidate % prime != 0))
            {
                primes.Add(candidate);
            }
        }

        return primes;
    }

    // The floor of the degree-th root by Newton's iteration from above, which decreases until it reaches the floor.
    private static BigInteger IntegerRoot(BigInteger value, int degree)
    {
        var root = BigInteger.One << (int)((value.GetBitLength() / degree) + 1);
        while (true)
        {
            var next = (((degree - 1) * root) + (value / BigInteger.Pow(root, degree - 1))) / degree;
            if (next >= root)
            {
                return root;
            }

            root = next;
        }
    }
}
