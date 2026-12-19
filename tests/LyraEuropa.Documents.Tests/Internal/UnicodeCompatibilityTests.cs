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
/// </summary>
public sealed class UnicodeCompatibilityTests
{
    private static readonly string[] Mixed =
    [
        "ﬁﬂﬃ office", "ＡＢＣ１２３！", "x² H₂O ¼ ㎒ ℡", "①②⑳ ㉑", "한국어 ㄱㅏ 가", "é ạ̈ Å",
        "ǅ ẛ̣ ｶﾞ ﾊﾟ", "été-ﬁ①", "pass word", "Ⅸ", "ﷺ", "\U0001D400\U0001D7CE",
    ];

    private static string Managed(string text)
    {
        using var scope = DocumentCrypto.UseManaged();
        return UnicodeCompatibility.NormalizeKc(text);
    }

    [Fact]
    public void Every_scalar_value_normalizes_as_the_platform_does()
    {
        var mismatches = new List<string>();
        for (var start = 0; start <= 0x10FFFF; start += 256)
        {
            var block = new StringBuilder();
            for (var codePoint = start; codePoint < start + 256; codePoint++)
            {
                if (codePoint is not (>= 0xD800 and <= 0xDFFF) and not 0xFFFE)
                {
                    block.Append(char.ConvertFromUtf32(codePoint));
                }
            }

            var text = block.ToString();
            if (Managed(text) != text.Normalize(NormalizationForm.FormKC))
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
