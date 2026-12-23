// SPDX-License-Identifier: EUPL-1.2
using System.IO.Compression;
using System.Text;
using LyraEuropa.Documents.Internal.Crypto;

namespace LyraEuropa.Documents.Internal;

/// <summary>
/// Normalization form KC (Unicode Standard Annex #15) where the platform cannot compute it: in the browser the
/// runtime refuses the compatibility forms KC and KD but still gives the canonical forms C and D. NFKC is NFC of the
/// text in which every code point that has a compatibility decomposition is replaced by its full NFKD expansion:
/// the canonical decomposition of NFC then completes the NFKD of the whole text, canonical ordering included.
/// <para>
/// The mappings are Unicode compatibility-decomposition data (version 17.0, licence in <c>Resources/LICENSE-Unicode.txt</c>)
/// that <c>.github/scripts/unicode-compatibility.cs</c> derives from the normalization of a runtime that has it (every scalar value
/// whose NFKD differs from its NFD), embedded as
/// <c>Resources/CompatibilityDecompositions.bin</c>: a deflated sequence of records, each the code point in 3
/// big-endian bytes, the number of code points of its NFKD in 1 byte, then those code points in 3 bytes each. It is
/// loaded on first use only.
/// </para>
/// </summary>
internal static class UnicodeCompatibility
{
    private const string ResourceName = "LyraEuropa.Documents.Resources.CompatibilityDecompositions.bin";

    private static readonly Lazy<Dictionary<int, string>> Decompositions = new(Load);

    /// <summary>The text in NFKC: the platform's form KC, or the embedded mappings then form C when the package runs
    /// its managed fallbacks (in the browser, or inside <see cref="DocumentCrypto.UseManaged"/>).</summary>
    /// <exception cref="ArgumentException">The text holds an invalid code point (a lone surrogate, U+FFFE).</exception>
    public static string NormalizeKc(string text) => DocumentCrypto.UsesManaged
        ? Expand(text).Normalize(NormalizationForm.FormC)
        : text.Normalize(NormalizationForm.FormKC);

    // Lone surrogates are kept as they are, so form C refuses them as form KC does.
    private static string Expand(string text)
    {
        var map = Decompositions.Value;
        var expanded = new StringBuilder(text.Length);
        for (var i = 0; i < text.Length; i++)
        {
            var pair = char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]);
            var codePoint = pair ? char.ConvertToUtf32(text[i], text[i + 1]) : text[i];
            if (map.TryGetValue(codePoint, out var decomposition))
            {
                expanded.Append(decomposition);
            }
            else
            {
                expanded.Append(text, i, pair ? 2 : 1);
            }

            i += pair ? 1 : 0;
        }

        return expanded.ToString();
    }

    private static Dictionary<int, string> Load()
    {
        using var resource = typeof(UnicodeCompatibility).Assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException($"The resource '{ResourceName}' is missing from the assembly.");
        using var inflated = new DeflateStream(resource, CompressionMode.Decompress);
        using var memory = new MemoryStream();
        inflated.CopyTo(memory);
        var data = memory.GetBuffer().AsSpan(0, (int)memory.Length);

        var map = new Dictionary<int, string>();
        for (var offset = 0; offset < data.Length;)
        {
            var codePoint = Read24(data, offset);
            var count = data[offset + 3];
            offset += 4;
            var decomposition = new StringBuilder(count);
            for (var k = 0; k < count; k++, offset += 3)
            {
                decomposition.Append(char.ConvertFromUtf32(Read24(data, offset)));
            }

            map[codePoint] = decomposition.ToString();
        }

        return map;
    }

    private static int Read24(ReadOnlySpan<byte> data, int offset) => (data[offset] << 16) | (data[offset + 1] << 8) | data[offset + 2];
}
