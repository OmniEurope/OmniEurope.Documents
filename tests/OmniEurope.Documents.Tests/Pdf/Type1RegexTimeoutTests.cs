// SPDX-License-Identifier: EUPL-1.2
using System.Reflection;
using System.Text.RegularExpressions;
using OmniEurope.Documents.Pdf.Rendering.Fonts;

namespace OmniEurope.Documents.Tests.Pdf;

/// <summary>A font program comes from an untrusted file: every pattern that reads it must stop on its own.</summary>
public sealed class Type1RegexTimeoutTests
{
    [Fact]
    public void Every_pattern_reading_a_font_program_has_a_match_timeout()
    {
        var patterns = typeof(Type1Font).GetFields(BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)
            .Where(f => f.FieldType == typeof(Regex))
            .Select(f => (f.Name, Regex: (Regex)f.GetValue(null)!))
            .ToList();

        Assert.True(patterns.Count >= 4, "the four patterns of the Type 1 reader are expected as static fields");
        Assert.All(patterns, p => Assert.NotEqual(Regex.InfiniteMatchTimeout, p.Regex.MatchTimeout));
    }
}
