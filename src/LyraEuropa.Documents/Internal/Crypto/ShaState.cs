// SPDX-License-Identifier: EUPL-1.2
using System.Numerics;

namespace LyraEuropa.Documents.Internal.Crypto;

/// <summary>What the 32-bit and the 64-bit hashes of FIPS 180-4 do alike with their hash value.</summary>
internal static class ShaState
{
    /// <summary>The last step of a block (§6.2.2 and §6.4.2, step 4): the working variables are added to the hash value.</summary>
    public static void Add<T>(Span<T> state, ReadOnlySpan<T> working)
        where T : IBinaryInteger<T>
    {
        for (var i = 0; i < state.Length; i++)
        {
            state[i] = unchecked(state[i] + working[i]);
        }
    }
}
