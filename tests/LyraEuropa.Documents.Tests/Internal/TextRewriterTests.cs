// SPDX-License-Identifier: EUPL-1.2
using System.Text;
using LyraEuropa.Documents.Internal;

namespace LyraEuropa.Documents.Tests.Internal;

/// <summary>The surrogate-pair loop shared by the XML and HTML text encoders.</summary>
public sealed class TextRewriterTests
{
    [Theory]
    [InlineData("a\uD83D\uDE00", 1, true)]
    [InlineData("a\uD83D\uDE00", 2, false)]
    [InlineData("a\uD83D", 1, false)]
    [InlineData("\uDE00\uD83D", 0, false)]
    [InlineData("ab", 0, false)]
    public void A_pair_is_a_high_surrogate_followed_by_a_low_surrogate(string text, int index, bool expected) =>
        Assert.Equal(expected, TextRewriter.IsPairAt(text, index));

    [Fact]
    public void Valid_pairs_pass_through_and_every_other_character_is_rewritten()
    {
        var output = new StringBuilder();

        TextRewriter.Append(output, "a\uD83D\uDE00b\uD83D", static (target, source, i) => target.Append(char.ToUpperInvariant(source[i])).Append('.'));

        Assert.Equal("A.\uD83D\uDE00B.\uD83D.", output.ToString());
    }
}
