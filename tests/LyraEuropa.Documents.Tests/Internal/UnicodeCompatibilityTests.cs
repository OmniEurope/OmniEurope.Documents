// SPDX-License-Identifier: EUPL-1.2
using System.Text;
using LyraEuropa.Documents.Internal;
using LyraEuropa.Documents.Internal.Crypto;
using LyraEuropa.Documents.Pdf.Reading;

namespace LyraEuropa.Documents.Tests.Internal;

/// <summary>
/// The NFKC used where the platform has none (the browser) gives the platform's form KC on the desktop: for every
/// scalar value, one string per block of 256 code points so that neighbours also compose; for strings mixing
/// ligatures, fullwidth forms, superscripts, circled digits, Hangul and combining marks; and through SASLprep.
/// The platform may know an older Unicode version than the embedded mappings: the characters added since are listed
/// here with their decomposition, checked on every platform, and given to an older one already decomposed.
/// </summary>
public sealed class UnicodeCompatibilityTests
{
    private static readonly string[] Mixed =
    [
        "ﬁﬂﬃ office", "ＡＢＣ１２３！", "x² H₂O ¼ ㎒ ℡", "①②⑳ ㉑", "한국어 ㄱㅏ 가", "é ạ̈ Å",
        "ǅ ẛ̣ ｶﾞ ﾊﾟ", "été-ﬁ①", "pass word", "Ⅸ", "ﷺ", "\U0001D400\U0001D7CE",
    ];

    // The compatibility characters of Unicode 16.0 (outlined capital letters and digits) and 17.0 (modifier letter
    // capital S), as the Unicode Character Database decomposes them.
    private static readonly Dictionary<int, string> Recent = Enumerable.Range(0, 26).Select(i => (CodePoint: 0x1CCD6 + i, Text: (char)('A' + i)))
        .Concat(Enumerable.Range(0, 10).Select(i => (CodePoint: 0x1CCF0 + i, Text: (char)('0' + i)))).Append((CodePoint: 0xA7F1, Text: 'S'))
        .ToDictionary(c => c.CodePoint, c => c.Text.ToString());

    // The character as a platform that may not know it has to be given it.
    private static string ForPlatform(int codePoint)
    {
        var text = char.ConvertFromUtf32(codePoint);
        return Recent.TryGetValue(codePoint, out var decomposition) && text.Normalize(NormalizationForm.FormKC) == text ? decomposition : text;
    }

    private static string Managed(string text)
    {
        using var scope = DocumentCrypto.UseManaged();
        return UnicodeCompatibility.NormalizeKc(text);
    }

    [Fact]
    public void The_characters_of_recent_Unicode_versions_are_decomposed_on_every_platform()
    {
        Assert.Equal(37, Recent.Count);
        Assert.All(Recent, c => Assert.Equal(c.Value, Managed(char.ConvertFromUtf32(c.Key))));
    }

    [Fact]
    public void Every_scalar_value_normalizes_as_the_platform_does()
    {
        var mismatches = new List<string>();
        for (var start = 0; start <= 0x10FFFF; start += 256)
        {
            var (block, platform) = (new StringBuilder(), new StringBuilder());
            for (var codePoint = start; codePoint < start + 256; codePoint++)
            {
                if (codePoint is not (>= 0xD800 and <= 0xDFFF) and not 0xFFFE)
                {
                    block.Append(char.ConvertFromUtf32(codePoint));
                    platform.Append(ForPlatform(codePoint));
                }
            }

            if (Managed(block.ToString()) != platform.ToString().Normalize(NormalizationForm.FormKC))
            {
                mismatches.Add($"U+{start:X4}");
            }
        }

        Assert.Empty(mismatches);
    }

    [Fact]
    public void Mixed_strings_normalize_as_the_platform_does()
    {
        Assert.All(Mixed, text => Assert.Equal(text.Normalize(NormalizationForm.FormKC), Managed(text)));
        Assert.Equal(string.Concat(Mixed).Normalize(NormalizationForm.FormKC), Managed(string.Concat(Mixed)));
    }

    [Fact]
    public void Invalid_code_points_are_refused_both_ways()
    {
        Assert.Throws<ArgumentException>(() => "a￾".Normalize(NormalizationForm.FormKC));
        Assert.Throws<ArgumentException>(() => Managed("a￾"));
        Assert.Throws<ArgumentException>(() => Managed("a\uD800"));
    }

    [Fact]
    public void Saslprep_gives_the_same_password_bytes_both_ways()
    {
        foreach (var password in Mixed)
        {
            var platform = SaslPrep.PasswordBytes(password);
            byte[] managed;
            using (DocumentCrypto.UseManaged())
            {
                managed = SaslPrep.PasswordBytes(password);
            }

            Assert.Equal(platform, managed);
        }
    }
}
