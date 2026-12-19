// SPDX-License-Identifier: EUPL-1.2
using System.Reflection;
using System.Text.RegularExpressions;
using LyraEuropa.Documents.Pdf.Rendering.Fonts;
using LyraEuropa.Documents.Pdf.Text;

namespace LyraEuropa.Documents.Tests.Pdf;

/// <summary>A font program comes from an untrusted file: every pattern that reads it must stop on its own.</summary>
public sealed class Type1RegexTimeoutTests
{
    [Fact]
    public void Every_pattern_reading_a_font_program_has_a_match_timeout()
    {
        // The encoding pattern is shared with the text decoder, so it lives beside it; the others are the reader's own.
        var patterns = new[] { typeof(Type1Font), typeof(Type1Encoding) }
            .SelectMany(type => type.GetFields(BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public))
            .Where(f => f.FieldType == typeof(Regex))
            .Select(f => (f.Name, Regex: (Regex)f.GetValue(null)!))
            .ToList();

        Assert.True(patterns.Count >= 4, "the four patterns of the Type 1 reader are expected as static fields");
        Assert.All(patterns, p => Assert.NotEqual(Regex.InfiniteMatchTimeout, p.Regex.MatchTimeout));
    }

    [Fact]
    public void A_pattern_timeout_on_a_font_program_is_reported_as_damaged_data_with_the_timeout_inside()
    {
        var timeout = new RegexMatchTimeoutException("input", "pattern", TimeSpan.FromMilliseconds(1));

        var exception = Assert.Throws<InvalidDataException>(() => LyraEuropa.Documents.Internal.RegexLimits.ReadBounded<int>(() => throw timeout, "A Type 1 font program"));

        Assert.Same(timeout, exception.InnerException);
    }

    [Fact]
    public void A_font_program_without_a_timeout_is_read_unchanged()
    {
        Assert.Equal(7, LyraEuropa.Documents.Internal.RegexLimits.ReadBounded(() => 7, "A Type 1 font program"));
    }}
